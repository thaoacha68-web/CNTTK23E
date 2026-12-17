using System.Text;
using System.Text.Json;
using EduSubmit.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

var host = Environment.GetEnvironmentVariable("RabbitMq__HostName") ?? "localhost";
var worker = Environment.GetEnvironmentVariable("WORKER_NAME") ?? "W1";
var delay = int.TryParse(Environment.GetEnvironmentVariable("GRADING_DELAY_SECONDS"), out var seconds) ? Math.Clamp(seconds, 1, 3600) : 2;
var factory = new ConnectionFactory { HostName = host, AutomaticRecoveryEnabled = true, NetworkRecoveryInterval = TimeSpan.FromSeconds(10) };
await using var connection = await factory.CreateConnectionAsync($"Grading.Worker-{worker}");
await using var channel = await connection.CreateChannelAsync();
await channel.QueueDeclareAsync(MessagingNames.GradingQueue, durable: true, exclusive: false, autoDelete: false);
await channel.BasicQosAsync(0, 1, false);
var consumer = new AsyncEventingBasicConsumer(channel);
consumer.ReceivedAsync += async (_, ea) =>
{
    try
    {
        var job = JsonSerializer.Deserialize<GradingJobMessage>(Encoding.UTF8.GetString(ea.Body.Span));
        if (job is null || string.IsNullOrWhiteSpace(job.AnswerText))
        {
            Console.WriteLine("Thong diep khong hop le -> nack, requeue=false");
            await channel.BasicNackAsync(ea.DeliveryTag, false, false);
            return;
        }
        Console.WriteLine($"[{worker}] Nhan #{job.SubmissionId} (priority={job.Priority}){(ea.Redelivered ? " GIAO LAI" : "")}, cham {delay}s...");
        await Task.Delay(TimeSpan.FromSeconds(delay));
        var n = job.AnswerText.Length;
        var score = n >= 80 ? 10 : n >= 40 ? 8 : n >= 12 ? 6 : 3;
        Console.WriteLine($"[{worker}] Da cham submission {job.SubmissionId}: score={score}, student={job.StudentId}, priority={job.Priority}");
        await channel.BasicAckAsync(ea.DeliveryTag, false);
    }
    catch (JsonException ex) { Console.Error.WriteLine($"JSON hong: {ex.Message}"); await channel.BasicNackAsync(ea.DeliveryTag, false, false); }
    catch (Exception ex) { Console.Error.WriteLine($"Loi tam thoi: {ex.Message}; requeue=true"); await channel.BasicNackAsync(ea.DeliveryTag, false, true); }
};
await channel.BasicConsumeAsync(MessagingNames.GradingQueue, false, consumer);
Console.WriteLine($"[{worker}] Dang lang nghe {MessagingNames.GradingQueue} tai {host}. Ctrl+C de dung.");
await Task.Delay(Timeout.InfiniteTimeSpan);
