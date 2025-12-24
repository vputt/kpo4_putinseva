using Microsoft.EntityFrameworkCore;
using OrdersService.Data;
using OrdersService.Models;
using Shared.Messaging;
using System.Text.Json;

namespace OrdersService.Services;

public class OutboxProcessor : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly RabbitMqService _rabbitMqService;
    private readonly ILogger<OutboxProcessor> _logger;

    public OutboxProcessor(
        IServiceProvider serviceProvider,
        RabbitMqService rabbitMqService,
        ILogger<OutboxProcessor> logger)
    {
        _serviceProvider = serviceProvider;
        _rabbitMqService = rabbitMqService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

                var unprocessedMessages = await context.OutboxMessages
                    .Where(m => !m.Processed)
                    .OrderBy(m => m.CreatedAt)
                    .Take(10)
                    .ToListAsync(stoppingToken);

                foreach (var message in unprocessedMessages)
                {
                    try
                    {
                        var routingKey = message.EventType switch
                        {
                            "OrderPaymentRequest" => "order.payment.request",
                            _ => "unknown"
                        };

                        _rabbitMqService.Publish(routingKey, message.Payload);
                        
                        message.Processed = true;
                        message.ProcessedAt = DateTime.UtcNow;
                        await context.SaveChangesAsync(stoppingToken);
                        
                        _logger.LogInformation("Processed outbox message {MessageId}", message.Id);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error processing outbox message {MessageId}", message.Id);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in outbox processor");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}

