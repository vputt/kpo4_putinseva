using Microsoft.EntityFrameworkCore;
using OrdersService.Data;
using OrdersService.Models;
using Shared.Messaging;
using Shared.Models;
using System.Text.Json;

namespace OrdersService.Services;

public class PaymentResultProcessor : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly RabbitMqService _rabbitMqService;
    private readonly ILogger<PaymentResultProcessor> _logger;

    public PaymentResultProcessor(
        IServiceProvider serviceProvider,
        RabbitMqService rabbitMqService,
        ILogger<PaymentResultProcessor> logger)
    {
        _serviceProvider = serviceProvider;
        _rabbitMqService = rabbitMqService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _rabbitMqService.Consume<PaymentResult>(
            "orders.payment.result",
            "payment.result",
            async (result, deliveryTag, messageId) =>
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
                    var orderService = scope.ServiceProvider.GetRequiredService<OrderService>();

                    var order = await orderService.GetOrderByIdAsync(result.OrderId);
                    if (order != null)
                    {
                        var newStatus = result.Success ? OrderStatus.FINISHED : OrderStatus.CANCELLED;
                        
                        if (order.Status == OrderStatus.NEW)
                        {
                            await orderService.UpdateOrderStatusAsync(result.OrderId, newStatus);
                            _logger.LogInformation("Updated order {OrderId} status to {Status}", result.OrderId, newStatus);
                        }
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing payment result");
                    return false;
                }
            });

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}

