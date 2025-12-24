using Microsoft.EntityFrameworkCore;
using PaymentsService.Data;
using PaymentsService.Models;
using Shared.Messaging;
using System.Text.Json;

namespace PaymentsService.Services;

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
                var context = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

                var unprocessedMessages = await context.OutboxMessages
                    .Where(m => !m.Processed)
                    .OrderBy(m => m.CreatedAt)
                    .Take(10)
                    .ToListAsync(stoppingToken);

                foreach (var message in unprocessedMessages)
                {
                    try
                    {
                        _rabbitMqService.Publish("payment.result", message.Payload);
                        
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

