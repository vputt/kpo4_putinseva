using Microsoft.EntityFrameworkCore;
using PaymentsService.Data;
using PaymentsService.Models;
using Shared.Messaging;
using Shared.Models;
using System.Text.Json;

namespace PaymentsService.Services;

public class InboxProcessor : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly RabbitMqService _rabbitMqService;
    private readonly ILogger<InboxProcessor> _logger;

    public InboxProcessor(
        IServiceProvider serviceProvider,
        RabbitMqService rabbitMqService,
        ILogger<InboxProcessor> logger)
    {
        _serviceProvider = serviceProvider;
        _rabbitMqService = rabbitMqService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _rabbitMqService.Consume<OrderPaymentRequest>(
            "payments.payment.request",
            "order.payment.request",
            async (message, deliveryTag, messageId) =>
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

                    var existing = await context.InboxMessages
                        .FirstOrDefaultAsync(m => m.MessageId == messageId, stoppingToken);
                    
                    if (existing == null)
                    {
                        var inboxMessage = new InboxMessage
                        {
                            Id = Guid.NewGuid(),
                            MessageId = messageId,
                            EventType = "OrderPaymentRequest",
                            Payload = JsonSerializer.Serialize(message),
                            Processed = false,
                            CreatedAt = DateTime.UtcNow
                        };

                        context.InboxMessages.Add(inboxMessage);
                        await context.SaveChangesAsync(stoppingToken);
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error receiving message");
                    return false;
                }
            });

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
                var accountService = scope.ServiceProvider.GetRequiredService<AccountService>();

                var unprocessedMessages = await context.InboxMessages
                    .Where(m => !m.Processed)
                    .OrderBy(m => m.CreatedAt)
                    .Take(10)
                    .ToListAsync(stoppingToken);

                foreach (var inboxMessage in unprocessedMessages)
                {
                    // Transactional Inbox - part 2 + Transactional Outbox - part 1: обработка и создание результата в одной транзакции
                    using var transaction = await context.Database.BeginTransactionAsync(stoppingToken);
                    try
                    {
                        var request = JsonSerializer.Deserialize<OrderPaymentRequest>(inboxMessage.Payload);
                        if (request == null)
                        {
                            await transaction.RollbackAsync(stoppingToken);
                            continue;
                        }

                        // Transactional Inbox - part 2: выполняем задачу (обработка платежа)
                        var (success, failReason) = await accountService.ProcessPaymentAsync(
                            request.UserId,
                            request.OrderId,
                            request.Amount);

                        // Transactional Outbox - part 1: записываем задачу на отправку события в очередь
                        // Согласно схеме: нет счета → fail, недостаточно денег → fail, успешно → success
                        var result = new PaymentResult
                        {
                            OrderId = request.OrderId,
                            UserId = request.UserId,
                            Success = success,
                            Message = success ? "Payment successful" : $"Payment failed: {failReason ?? "Unknown error"}"
                        };

                        var outboxMessage = new OutboxMessage
                        {
                            Id = Guid.NewGuid(),
                            EventType = "PaymentResult",
                            Payload = JsonSerializer.Serialize(result),
                            Processed = false,
                            CreatedAt = DateTime.UtcNow
                        };

                        context.OutboxMessages.Add(outboxMessage);
                        inboxMessage.Processed = true;
                        inboxMessage.ProcessedAt = DateTime.UtcNow;
                        
                        // Сохраняем все изменения в одной транзакции
                        await context.SaveChangesAsync(stoppingToken);
                        await transaction.CommitAsync(stoppingToken);

                        _logger.LogInformation("Processed inbox message {MessageId}, payment {Success}", inboxMessage.Id, success ? "successful" : "failed");
                    }
                    catch (Exception ex)
                    {
                        await transaction.RollbackAsync(stoppingToken);
                        _logger.LogError(ex, "Error processing inbox message {MessageId}", inboxMessage.Id);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in inbox processor");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}

