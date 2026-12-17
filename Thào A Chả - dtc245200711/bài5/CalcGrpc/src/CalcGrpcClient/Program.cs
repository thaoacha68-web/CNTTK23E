using CalcGrpc;
using Grpc.Core;
using Grpc.Net.Client;

var serverUrl = args.FirstOrDefault() ?? "http://localhost:5200";
using var channel = GrpcChannel.ForAddress(serverUrl);
var client = new Calculator.CalculatorClient(channel);

Console.WriteLine($"Da ket noi den CalcGrpcService tai {serverUrl}.");
Console.WriteLine($"Add(10, 20) = {(await client.AddAsync(new CalcRequest { A = 10, B = 20 })).Result}");
Console.WriteLine($"Subtract(10, 3) = {(await client.SubtractAsync(new CalcRequest { A = 10, B = 3 })).Result}");
Console.WriteLine($"Multiply(7, 8) = {(await client.MultiplyAsync(new CalcRequest { A = 7, B = 8 })).Result}");
Console.WriteLine($"Divide(100, 4) = {(await client.DivideAsync(new CalcRequest { A = 100, B = 4 })).Result}");

try
{
    await client.DivideAsync(new CalcRequest { A = 10, B = 0 });
}
catch (RpcException ex)
{
    Console.WriteLine($"Divide(10, 0) -> Loi RPC: {ex.StatusCode} - {ex.Status.Detail}");
}

try
{
    await client.AddAsync(new CalcRequest { A = 1, B = 2 }, deadline: DateTime.UtcNow.AddMilliseconds(-1));
}
catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
{
    Console.WriteLine("Add voi deadline qua khu -> DeadlineExceeded");
}

using (var cancellation = new CancellationTokenSource())
{
    cancellation.Cancel();
    try
    {
        await client.AddAsync(new CalcRequest { A = 3, B = 4 }, cancellationToken: cancellation.Token);
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled)
    {
        Console.WriteLine("Add bi huy -> Cancelled");
    }
}

Console.WriteLine("Server streaming: bang cuu chuong 7");
using (var call = client.MultiplicationTable(new TableRequest { Number = 7, DelayMs = 100 }))
{
    await foreach (var row in call.ResponseStream.ReadAllAsync())
        Console.WriteLine($"nhan dong {row.Step,2}: {row.Line}");
}

Console.WriteLine("Luồng co deadline 700 ms, moi dong 200 ms");
try
{
    using var call = client.MultiplicationTable(new TableRequest { Number = 9, DelayMs = 200 }, deadline: DateTime.UtcNow.AddMilliseconds(700));
    await foreach (var row in call.ResponseStream.ReadAllAsync()) Console.WriteLine(row.Line);
}
catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
{
    Console.WriteLine("-> Loi RPC: DeadlineExceeded; luong bi cat theo deadline");
}
