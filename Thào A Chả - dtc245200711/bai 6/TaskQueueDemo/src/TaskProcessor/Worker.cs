using System.Text;
using System.Text.Json;
using Messaging.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

public sealed class QueueWorker(IConnection connection, IConfiguration config, ILogger<QueueWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(QueueNames.TaskQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
        await channel.BasicQosAsync(0, (ushort)Math.Clamp(config.GetValue("Worker:PrefetchCount", 1), 1, 1000), false, stoppingToken);
        var name = config.GetValue<string>("Worker:Name") ?? "W1";
        var delay = Math.Max(0, config.GetValue("Worker:DelaySeconds", 2));
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var task = JsonSerializer.Deserialize<TaskMessage>(Encoding.UTF8.GetString(ea.Body.Span));
                if (task is null) { await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken); return; }
                logger.LogInformation("[{Worker}] Nhan {Id} (uu tien {Priority}){Redelivered}; dang xu ly", name, task.TaskId, task.Priority, ea.Redelivered ? " GIAO LAI" : "");
                await Task.Delay(TimeSpan.FromSeconds(task.Priority >= 3 ? 1 : delay), stoppingToken);
                logger.LogInformation("[{Worker}] Xong {Id} -> ack", name, task.TaskId);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
            catch (JsonException ex) { logger.LogError(ex, "Thong diep hong -> nack, requeue=false"); await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { logger.LogError(ex, "Loi tam thoi -> nack, requeue=true"); await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken); }
        };
        await channel.BasicConsumeAsync(QueueNames.TaskQueue, false, consumer, stoppingToken);
        logger.LogInformation("{Worker} dang lang nghe {Queue}", name, QueueNames.TaskQueue);
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }
}
