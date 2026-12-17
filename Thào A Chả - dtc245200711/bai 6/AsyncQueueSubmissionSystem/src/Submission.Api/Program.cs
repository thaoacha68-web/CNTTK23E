using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using EduSubmit.Contracts;
using RabbitMQ.Client;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://localhost:5000");
builder.Services.AddSingleton<SubmissionStore>();
builder.Services.AddSingleton<RabbitMqPublisher>();
var app = builder.Build();
app.MapGet("/", () => Results.Ok(new { service = "Submission.Api", queue = MessagingNames.GradingQueue, status = "Ready" }));
app.MapPost("/api/submissions", async (SubmitAssignmentRequest request, SubmissionStore store, RabbitMqPublisher publisher, CancellationToken ct) =>
{
    if (request.AssignmentId <= 0 || string.IsNullOrWhiteSpace(request.StudentId) || string.IsNullOrWhiteSpace(request.AnswerText))
        return Results.BadRequest(new { error = "assignmentId, studentId va answerText la bat buoc." });
    if (request.Priority is < 1 or > 3)
        return Results.BadRequest(new { error = "priority chi nhan 1 (thuong), 2 (cao), 3 (khan)." });
    var id = store.Create();
    var job = new GradingJobMessage(id, request.AssignmentId, request.StudentId.Trim(), request.AnswerText, DateTimeOffset.UtcNow, request.Priority);
    try { await publisher.PublishAsync(job, ct); }
    catch (Exception ex) { store.Remove(id); app.Logger.LogError(ex, "Khong the publish grading job"); return Results.Problem("RabbitMQ khong san sang.", statusCode: 503); }
    return Results.Accepted($"/api/submissions/{id}", new SubmissionAcceptedResponse(id, "Processing", $"/api/submissions/{id}"));
});
app.MapGet("/api/submissions/{id:int}", (int id, SubmissionStore store) => store.Get(id) is { } s ? Results.Ok(new SubmissionStatusResponse(id, s)) : Results.NotFound());
app.Run();

sealed class SubmissionStore
{
    private int _next = 1000;
    private readonly ConcurrentDictionary<int, string> _items = new();
    public int Create() { var id = Interlocked.Increment(ref _next); _items[id] = "Processing"; return id; }
    public string? Get(int id) => _items.GetValueOrDefault(id);
    public void Remove(int id) => _items.TryRemove(id, out _);
}

sealed class RabbitMqPublisher(IConfiguration configuration)
{
    public async Task PublishAsync(GradingJobMessage job, CancellationToken ct)
    {
        var factory = new ConnectionFactory { HostName = configuration["RabbitMq:HostName"] ?? "localhost" };
        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.QueueDeclareAsync(MessagingNames.GradingQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(job));
        await channel.BasicPublishAsync(string.Empty, MessagingNames.GradingQueue, false,
            new BasicProperties { ContentType = "application/json", MessageId = job.SubmissionId.ToString(), Persistent = true }, body, ct);
    }
}
