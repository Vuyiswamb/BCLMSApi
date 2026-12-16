using System.Diagnostics;
using System.Threading.Channels;

namespace BCLMSApi.Services;

public sealed record QueuedEmail(
    string To,
    string Subject,
    string Body,
    IReadOnlyDictionary<string, string>? InlineImages = null,
    bool HighPriority = false);

public interface IEmailDeliveryQueue
{
    bool TryQueue(QueuedEmail email);
}

public sealed class EmailDeliveryQueue(
    IServiceScopeFactory scopeFactory,
    ILogger<EmailDeliveryQueue> logger) : BackgroundService, IEmailDeliveryQueue
{
    private const int NormalQueueCapacity = 100;
    private const int PriorityQueueCapacity = 50;
    private const int NormalWorkerCount = 2;
    private const int PriorityWorkerCount = 2;
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30)
    ];
    private readonly Channel<QueuedEmail> normalQueue = Channel.CreateBounded<QueuedEmail>(new BoundedChannelOptions(NormalQueueCapacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = false,
        SingleWriter = false
    });
    private readonly Channel<QueuedEmail> priorityQueue = Channel.CreateBounded<QueuedEmail>(new BoundedChannelOptions(PriorityQueueCapacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = false,
        SingleWriter = false
    });

    public bool TryQueue(QueuedEmail email)
    {
        var writer = email.HighPriority ? priorityQueue.Writer : normalQueue.Writer;
        if (writer.TryWrite(email))
            return true;

        logger.LogError("Email delivery queue is full; email for {Recipient} was not accepted.", email.To);
        return false;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var priorityWorkers = Enumerable.Range(0, PriorityWorkerCount)
            .Select(worker => ProcessQueueAsync(priorityQueue.Reader, $"priority-{worker + 1}", stoppingToken));
        var normalWorkers = Enumerable.Range(0, NormalWorkerCount)
            .Select(worker => ProcessQueueAsync(normalQueue.Reader, $"normal-{worker + 1}", stoppingToken));
        var workers = priorityWorkers.Concat(normalWorkers)
            .ToArray();
        return Task.WhenAll(workers);
    }

    private async Task ProcessQueueAsync(ChannelReader<QueuedEmail> reader, string workerName, CancellationToken stoppingToken)
    {
        await foreach (var email in reader.ReadAllAsync(stoppingToken))
        {
            var started = Stopwatch.GetTimestamp();
            for (var attempt = 1; attempt <= RetryDelays.Length + 1; attempt++)
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
                    await emailService.SendEmailOffice365Async(email.To, email.Subject, email.Body, email.InlineImages);
                    logger.LogInformation("Queued email delivered by worker {Worker} after {Attempt} attempt(s) in {ElapsedMs} ms.",
                        workerName, attempt, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    break;
                }
                catch (Exception error) when (attempt <= RetryDelays.Length)
                {
                    logger.LogWarning(error, "Email delivery attempt {Attempt} failed for {Recipient}; retrying in {DelaySeconds} seconds.",
                        attempt, email.To, RetryDelays[attempt - 1].TotalSeconds);
                    await Task.Delay(RetryDelays[attempt - 1], stoppingToken);
                }
                catch (Exception error)
                {
                    logger.LogError(error, "Email delivery failed after all retries for {Recipient}.", email.To);
                }
            }
        }
    }
}
