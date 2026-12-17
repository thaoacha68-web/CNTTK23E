using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using EduSubmit.Grpc;
using Grpc.Core;
using Grpc.Net.Client;

var gradingUrl = args.ElementAtOrDefault(0) ?? "http://localhost:5101";
var restUrl = args.ElementAtOrDefault(1) ?? "http://localhost:5000";
const string studentId = "SV001";
const string answer = "gRPC dung hop dong proto de tao client stub va server stub.";
using var channel = GrpcChannel.ForAddress(gradingUrl);
var client = new GradingService.GradingServiceClient(channel);

var graded = await client.GradeSubmissionAsync(new GradeSubmissionRequest
{
    SubmissionId = 9001,
    AssignmentId = 1,
    StudentId = studentId,
    AnswerText = answer
}, deadline: DateTime.UtcNow.AddSeconds(3));
Console.WriteLine($"gRPC truc tiep: bai {graded.SubmissionId}, diem {graded.Score}, {graded.Grader}");

var history = await client.GetSubmissionHistoryAsync(new HistoryRequest { StudentId = studentId },
    deadline: DateTime.UtcNow.AddSeconds(3));
Console.WriteLine($"BT1 GetSubmissionHistory({studentId}): {history.Records.Count} ban ghi");

var jsonRequest = new { submissionId = 1001, assignmentId = 1, studentId, answerText = answer };
var grpcRequest = new GradeSubmissionRequest { SubmissionId = 1001, AssignmentId = 1, StudentId = studentId, AnswerText = answer };
var jsonRequestBytes = JsonSerializer.SerializeToUtf8Bytes(jsonRequest).Length;
var protobufRequestBytes = grpcRequest.CalculateSize() + 5; // envelope gRPC: 1 byte flag + 4 byte length
Console.WriteLine($"Payload 1 yeu cau: JSON {jsonRequestBytes} B | Protobuf+khung gRPC {protobufRequestBytes} B");
Console.WriteLine("So sanh 100 lan (thoi gian client; kich thuoc tren la payload, khong gom HTTP headers/socket):");

using var http = new HttpClient { BaseAddress = new Uri(restUrl) };
var benchBody = new { assignmentId = 1, studentId = "BENCH", answerText = answer };
try
{
    var restClock = Stopwatch.StartNew();
    for (var i = 0; i < 100; i++)
    {
        using var response = await http.PostAsJsonAsync("/api/grading", benchBody);
        response.EnsureSuccessStatusCode();
    }
    restClock.Stop();

    var grpcClock = Stopwatch.StartNew();
    for (var i = 0; i < 100; i++)
    {
        await client.GradeSubmissionAsync(new GradeSubmissionRequest
        {
            SubmissionId = 0, AssignmentId = 1, StudentId = "BENCH", AnswerText = answer
        }, deadline: DateTime.UtcNow.AddSeconds(3));
    }
    grpcClock.Stop();
    Console.WriteLine($"REST JSON: 100 yeu cau, {restClock.Elapsed.TotalMilliseconds:F1} ms");
    Console.WriteLine($"gRPC:      100 yeu cau, {grpcClock.Elapsed.TotalMilliseconds:F1} ms");
}
catch (HttpRequestException ex)
{
    Console.WriteLine($"Bo qua BT3: REST API chua san sang tai {restUrl} ({ex.Message})");
}

Console.WriteLine("BT2 WatchSubmissions: dang nghe 2 giay (Ctrl+C/huy se dong stream).");
using var watchDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
using var watch = client.WatchSubmissions(new WatchRequest { StudentId = studentId },
    deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: watchDeadline.Token);
try
{
    await foreach (var record in watch.ResponseStream.ReadAllAsync(watchDeadline.Token))
        Console.WriteLine($"[luong] bai {record.SubmissionId} cua {record.StudentId}: {record.Score} diem luc {record.GradedAt}");
}
catch (RpcException ex) when (ex.StatusCode is StatusCode.DeadlineExceeded or StatusCode.Cancelled)
{
    Console.WriteLine("Da dong luong theo deadline/huy ket noi.");
}
