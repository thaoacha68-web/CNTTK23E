using System.Collections.Concurrent;
using System.Threading.Channels;
using EduSubmit.Grpc;

namespace Grading.GrpcService;

public sealed class SubmissionStore
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<GradeRecord>> _history = new();
    private readonly ConcurrentDictionary<Guid, Subscriber> _subscribers = new();

    public IReadOnlyCollection<GradeRecord> History(string studentId) =>
        _history.TryGetValue(studentId, out var records)
            ? records.ToArray()
            : Array.Empty<GradeRecord>();

    public void Add(GradeRecord record)
    {
        _history.GetOrAdd(record.StudentId, _ => new ConcurrentQueue<GradeRecord>()).Enqueue(record);
        foreach (var subscriber in _subscribers.Values)
            if (subscriber.StudentId.Equals(record.StudentId, StringComparison.OrdinalIgnoreCase))
                subscriber.Channel.Writer.TryWrite(record);
    }

    public (Guid Id, ChannelReader<GradeRecord> Reader) Subscribe(string studentId)
    {
        var subscriber = new Subscriber(studentId);
        var id = Guid.NewGuid();
        _subscribers[id] = subscriber;
        return (id, subscriber.Channel.Reader);
    }

    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var subscriber))
            subscriber.Channel.Writer.TryComplete();
    }

    private sealed record Subscriber(string StudentId)
    {
        public Channel<GradeRecord> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<GradeRecord>();
    }
}
