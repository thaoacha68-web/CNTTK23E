namespace Submission.GrpcApi;

public sealed class SubmissionRepository
{
    private int _nextId = 1000;
    public int NextId() => Interlocked.Increment(ref _nextId);
}
