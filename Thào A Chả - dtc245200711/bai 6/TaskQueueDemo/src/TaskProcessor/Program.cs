using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<IConnection>(_ =>
{
    var factory = new ConnectionFactory { HostName = builder.Configuration["RabbitMQ:HostName"] ?? "localhost", AutomaticRecoveryEnabled = true, NetworkRecoveryInterval = TimeSpan.FromSeconds(10) };
    return factory.CreateConnectionAsync("TaskProcessor").GetAwaiter().GetResult();
});
builder.Services.AddHostedService<QueueWorker>();
await builder.Build().RunAsync();
