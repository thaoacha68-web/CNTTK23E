using System.Text;
using System.Text.Json;
using Messaging.Contracts;
using RabbitMQ.Client;

var count = args.Length > 0 && int.TryParse(args[0], out var parsed) ? Math.Clamp(parsed, 1, 1000) : 5;
var taskName = args.Length > 1 ? args[1] : "Cham bai";
var priority = args.Length > 2 && int.TryParse(args[2], out var p) ? Math.Clamp(p, 1, 3) : 1;
var host = Environment.GetEnvironmentVariable("RabbitMQ__HostName") ?? "localhost";
var factory = new ConnectionFactory { HostName = host };
await using var connection = await factory.CreateConnectionAsync("MessageSender");
await using var channel = await connection.CreateChannelAsync();
await channel.QueueDeclareAsync(QueueNames.TaskQueue, durable: true, exclusive: false, autoDelete: false);
for (var i = 1; i <= count; i++)
{
    var message = new TaskMessage($"TASK-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{i:0000}", $"{taskName} {i}", priority, DateTimeOffset.UtcNow);
    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
    await channel.BasicPublishAsync(string.Empty, QueueNames.TaskQueue, false,
        new BasicProperties { ContentType = "application/json", MessageId = message.TaskId, Persistent = true }, body);
    Console.WriteLine($"Da gui {message.TaskId}: {message.TaskName} (priority={priority}, {body.Length} byte)");
}
Console.WriteLine($"Xong. Da dua {count} cong viec vao '{QueueNames.TaskQueue}' tai {host}.");
