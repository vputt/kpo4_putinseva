using RabbitMQ.Client;
using System.Text;
using System.Text.Json;

namespace Shared.Messaging;

public class RabbitMqService : IDisposable
{
    private readonly IConnection _connection;
    private readonly IModel _channel;
    private readonly string _exchangeName;

    public RabbitMqService(string connectionString, string exchangeName = "gozon_exchange")
    {
        _exchangeName = exchangeName;
        var factory = new ConnectionFactory
        {
            Uri = new Uri(connectionString)
        };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        
        _channel.ExchangeDeclare(exchangeName, ExchangeType.Topic, durable: true);
    }

    public void Publish<T>(string routingKey, T message)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        var properties = _channel.CreateBasicProperties();
        properties.Persistent = true;
        properties.MessageId = Guid.NewGuid().ToString();
        
        _channel.BasicPublish(
            exchange: _exchangeName,
            routingKey: routingKey,
            basicProperties: properties,
            body: body);
    }

    public void Consume<T>(string queueName, string routingKey, Func<T, ulong, string, Task<bool>> handler)
    {
        _channel.QueueDeclare(queue: queueName, durable: true, exclusive: false, autoDelete: false);
        _channel.QueueBind(queue: queueName, exchange: _exchangeName, routingKey: routingKey);
        
        var consumer = new RabbitMQ.Client.Events.EventingBasicConsumer(_channel);
        consumer.Received += async (model, ea) =>
        {
            var body = ea.Body.ToArray();
            var message = JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(body));
            var deliveryTag = ea.DeliveryTag;
            var messageId = ea.BasicProperties.MessageId ?? Guid.NewGuid().ToString();
            
            if (message != null)
            {
                var success = await handler(message, deliveryTag, messageId);
                if (success)
                {
                    _channel.BasicAck(deliveryTag: deliveryTag, multiple: false);
                }
                else
                {
                    _channel.BasicNack(deliveryTag: deliveryTag, multiple: false, requeue: true);
                }
            }
        };
        
        _channel.BasicConsume(queue: queueName, autoAck: false, consumer: consumer);
    }

    public void Dispose()
    {
        _channel?.Close();
        _connection?.Close();
        _channel?.Dispose();
        _connection?.Dispose();
    }
}

