namespace Instagram.PhotoWorker;

// Placeholder: the SQS consumer loop is implemented by the owner.
internal sealed class Worker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Delay(Timeout.Infinite, stoppingToken);
}
