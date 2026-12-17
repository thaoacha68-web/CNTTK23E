using EduSubmit.Grpc;
using Grpc.Core;
using Grpc.Net.Client;
using Submission.GrpcApi;

var builder = WebApplication.CreateBuilder(args);
var gradingUrl = builder.Configuration["GradingUrl"] ?? "http://localhost:5101";
builder.Services.AddSingleton(_ => GrpcChannel.ForAddress(gradingUrl));
builder.Services.AddSingleton(provider => new GradingService.GradingServiceClient(provider.GetRequiredService<GrpcChannel>()));
builder.Services.AddSingleton<SubmissionRepository>();

var app = builder.Build();
app.MapGet("/", () => $"Submission.GrpcApi dang chay. POST /api/submissions -> gRPC {gradingUrl}");
app.MapPost("/api/submissions", async (SubmitAssignmentRequest? request,
    GradingService.GradingServiceClient gradingClient, SubmissionRepository repository,
    HttpContext httpContext) =>
{
    if (request is null || request.AssignmentId <= 0 || string.IsNullOrWhiteSpace(request.StudentId) || request.AnswerText is null)
        return Results.BadRequest(new { error = "assignmentId > 0, studentId va answerText la bat buoc." });

    var submissionId = repository.NextId();
    try
    {
        var reply = await gradingClient.GradeSubmissionAsync(new GradeSubmissionRequest
        {
            SubmissionId = submissionId,
            AssignmentId = request.AssignmentId,
            StudentId = request.StudentId,
            AnswerText = request.AnswerText
        }, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: httpContext.RequestAborted);
        var result = new SubmissionResult(reply.SubmissionId, reply.Score, reply.Feedback, reply.Grader);
        return Results.Ok(result);
    }
    catch (RpcException ex)
    {
        var status = ex.StatusCode == StatusCode.DeadlineExceeded ? 504 : 503;
        return Results.Problem(title: "Dich vu cham bai khong phan hoi",
            detail: $"gRPC {ex.StatusCode}: {ex.Status.Detail}", statusCode: status);
    }
});

app.MapPost("/api/grading", (BenchmarkRequest? request) =>
{
    if (request is null || string.IsNullOrWhiteSpace(request.StudentId) || request.AssignmentId <= 0)
        return Results.BadRequest(new { error = "assignmentId > 0 va studentId la bat buoc." });
    return Results.Ok(new SubmissionResult(0, GradingRules.Score(request.AnswerText ?? ""),
        GradingRules.Feedback(request.AnswerText ?? ""), "Submission.GrpcApi/REST"));
});

app.MapGet("/api/submissions/history/{studentId}", async (string studentId,
    GradingService.GradingServiceClient gradingClient, CancellationToken cancellationToken) =>
{
    try
    {
        var history = await gradingClient.GetSubmissionHistoryAsync(new HistoryRequest { StudentId = studentId },
            deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: cancellationToken);
        return Results.Ok(history);
    }
    catch (RpcException ex)
    {
        return Results.Problem(title: "Khong doc duoc lich su cham bai",
            detail: $"gRPC {ex.StatusCode}: {ex.Status.Detail}",
            statusCode: ex.StatusCode == StatusCode.InvalidArgument ? 400 : 503);
    }
});

app.Run();

public sealed record SubmitAssignmentRequest(int AssignmentId, string? StudentId, string? AnswerText);
public sealed record BenchmarkRequest(int AssignmentId, string? StudentId, string? AnswerText);
public sealed record SubmissionResult(int SubmissionId, int Score, string Feedback, string Grader);

public static class GradingRules
{
    public static int Score(string answer) => answer.Trim().Length switch { >= 80 => 10, >= 40 => 8, >= 12 => 6, _ => 3 };
    public static string Feedback(string answer) => Score(answer) >= 8
        ? "Bai nop co cau tra loi ro rang, du thong tin chinh."
        : "Bai nop can bo sung lap luan va vi du cu the hon.";
}
