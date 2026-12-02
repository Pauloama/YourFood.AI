using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using YourFood.Application.Interfaces;
using YourFood.Domain.Entities;
using YourFood.Domain.Repositories;

namespace YourFood.Infrastructure.External;

public class InMemoryPipelineJobQueue : IPipelineJobQueue
{
    private readonly Channel<PipelineJobWorkItem> _channel = Channel.CreateUnbounded<PipelineJobWorkItem>();

    public ValueTask EnqueueAsync(PipelineJobWorkItem item, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync(item, ct);

    public IAsyncEnumerable<PipelineJobWorkItem> ReadAllAsync(CancellationToken ct) =>
        _channel.Reader.ReadAllAsync(ct);
}

public class PipelineJobBackgroundService : BackgroundService
{
    private readonly InMemoryPipelineJobQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PipelineJobBackgroundService> _logger;

    public PipelineJobBackgroundService(
        InMemoryPipelineJobQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PipelineJobBackgroundService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in _queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var jobs = scope.ServiceProvider.GetRequiredService<IPipelineJobRepository>();
                var runner = scope.ServiceProvider.GetRequiredService<IPipelineProcessRunner>();
                var audit = scope.ServiceProvider.GetRequiredService<IAuditTrailService>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                var job = await jobs.GetByIdAsync(item.JobId, stoppingToken);
                if (job is null) continue;

                job.MarkRunning();
                await unitOfWork.SaveChangesAsync(stoppingToken);

                var (exitCode, outputLog, errorLog, reportJson) = await runner.ExecuteStepAsync(
                    item.Step,
                    item.DatasetFileName,
                    item.Seed,
                    stoppingToken);

                job.MarkCompleted(exitCode, outputLog, errorLog, reportJson);
                await audit.RecordAsync(
                    item.ActorUserId,
                    "PIPELINE_STEP_EXECUTED",
                    nameof(PipelineJob),
                    job.Id.ToString(),
                    new { item.Step, exitCode },
                    $"Background pipeline step {item.Step} finished with exit code {exitCode}",
                    stoppingToken);
                await unitOfWork.SaveChangesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Background pipeline job {JobId} failed.", item.JobId);
            }
        }
    }
}
