using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Producer;
using ClaimSphere.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services.Streaming;

// Where events go. A fake stands in for it in the tests.
public interface IEventPublisher
{
    Task PublishAsync(IReadOnlyList<string> events, CancellationToken cancellationToken);
}

// Sends events to the Eventstream custom endpoint, which speaks the Event Hubs protocol.
public sealed class EventstreamPublisher : IEventPublisher, IAsyncDisposable
{
    private readonly StreamingOptions _options;
    private EventHubProducerClient? _client;

    public EventstreamPublisher(IOptions<StreamingOptions> options) => _options = options.Value;

    public async Task PublishAsync(IReadOnlyList<string> events, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ConnectionString))
        {
            throw new InvalidOperationException("Streaming:ConnectionString isn't set.");
        }
        _client ??= new EventHubProducerClient(_options.ConnectionString);

        var batch = await _client.CreateBatchAsync(cancellationToken);
        try
        {
            foreach (var content in events)
            {
                var data = new EventData(content) { ContentType = "application/json" };
                if (batch.TryAdd(data)) continue;
                await _client.SendAsync(batch, cancellationToken);
                batch.Dispose();
                batch = await _client.CreateBatchAsync(cancellationToken);
                if (!batch.TryAdd(data)) throw new InvalidOperationException("An event is too large to send.");
            }
            if (batch.Count > 0) await _client.SendAsync(batch, cancellationToken);
        }
        finally
        {
            batch.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
    }
}

// Sends waiting events every few seconds, oldest first. If sending fails they stay waiting and go on a later try.
public class OutboxSender : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IEventPublisher _publisher;
    private readonly StreamingOptions _options;
    private readonly ILogger<OutboxSender> _logger;

    public OutboxSender(IServiceScopeFactory scopes, IEventPublisher publisher, IOptions<StreamingOptions> options, ILogger<OutboxSender> logger)
    {
        _scopes = scopes;
        _publisher = publisher;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cleanedAt = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await SendBatchAsync(context, _publisher, _options, _logger, stoppingToken);
                if (DateTime.UtcNow - cleanedAt > TimeSpan.FromHours(1))
                {
                    await RemoveOldAsync(context, _options, DateTime.UtcNow, stoppingToken);
                    cleanedAt = DateTime.UtcNow;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't work through the event outbox; trying again shortly.");
            }
            await Task.Delay(TimeSpan.FromSeconds(_options.SendEverySeconds), stoppingToken);
        }
    }

    // One round: returns how many events went out.
    public static async Task<int> SendBatchAsync(ApplicationDbContext context, IEventPublisher publisher, StreamingOptions options,
        ILogger logger, CancellationToken cancellationToken)
    {
        var waiting = await context.OutboxEvents.Where(e => e.SentAt == null).OrderBy(e => e.Id)
            .Take(options.BatchSize).ToListAsync(cancellationToken);
        if (waiting.Count == 0) return 0;

        try
        {
            await publisher.PublishAsync(waiting.Select(e => e.Content).ToList(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            foreach (var row in waiting) row.Attempts++;
            await context.SaveChangesAsync(cancellationToken);
            logger.LogWarning(ex, "Couldn't send {Count} live event(s); they stay in the outbox.", waiting.Count);
            return 0;
        }

        var sentAt = DateTime.UtcNow;
        foreach (var row in waiting)
        {
            row.Attempts++;
            row.SentAt = sentAt;
        }
        await context.SaveChangesAsync(cancellationToken);
        return waiting.Count;
    }

    // Sent events are only kept for a few days (decision 10.2).
    public static async Task<int> RemoveOldAsync(ApplicationDbContext context, StreamingOptions options, DateTime now, CancellationToken cancellationToken)
    {
        var cutoff = now.AddDays(-options.KeepSentDays);
        var old = await context.OutboxEvents.Where(e => e.SentAt != null && e.SentAt < cutoff).ToListAsync(cancellationToken);
        context.OutboxEvents.RemoveRange(old);
        await context.SaveChangesAsync(cancellationToken);
        return old.Count;
    }
}
