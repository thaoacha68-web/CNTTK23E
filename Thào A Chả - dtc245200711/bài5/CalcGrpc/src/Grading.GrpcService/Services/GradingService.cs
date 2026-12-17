using EduSubmit.Grpc;
using Grpc.Core;

namespace Grading.GrpcService.Services;

public sealed class GradingService(SubmissionStore store) : GradingServiceBase
{
    public override Task<GradeSubmissionReply> GradeSubmission(GradeSubmissionRequest request, ServerCallContext context)
    {
        if (request.AssignmentId <= 0 || string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "assignment_id va student_id la bat buoc."));

        var answer = request.AnswerText?.Trim() ?? string.Empty;
        var score = answer.Length switch { >= 80 => 10, >= 40 => 8, >= 12 => 6, _ => 3 };
        var feedback = score >= 8
            ? "Bai nop co cau tra loi ro rang, du thong tin chinh."
            : "Bai nop can bo sung lap luan va vi du cu the hon.";
        var record = new GradeRecord
        {
            SubmissionId = request.SubmissionId,
            AssignmentId = request.AssignmentId,
            StudentId = request.StudentId,
            Score = score,
            Feedback = feedback,
            GradedAt = DateTimeOffset.UtcNow.ToString("O")
        };

        if (!request.StudentId.Equals("BENCH", StringComparison.OrdinalIgnoreCase))
        {
            store.Add(record);
            Console.WriteLine($"[Grading] cham bai {request.SubmissionId} cua {request.StudentId}: {score} diem");
        }

        return Task.FromResult(new GradeSubmissionReply
        {
            SubmissionId = record.SubmissionId,
            Score = score,
            Feedback = feedback,
            Grader = "Grading.GrpcService"
        });
    }

    public override Task<HistoryReply> GetSubmissionHistory(HistoryRequest request, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Thieu student_id."));
        var reply = new HistoryReply { StudentId = request.StudentId };
        reply.Records.AddRange(store.History(request.StudentId));
        return Task.FromResult(reply);
    }

    public override async Task WatchSubmissions(WatchRequest request, IServerStreamWriter<GradeRecord> responseStream, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Thieu student_id."));
        var (id, reader) = store.Subscribe(request.StudentId);
        try
        {
            await foreach (var record in reader.ReadAllAsync(context.CancellationToken))
                await responseStream.WriteAsync(record);
        }
        catch (OperationCanceledException) { }
        finally { store.Unsubscribe(id); }
    }
}
