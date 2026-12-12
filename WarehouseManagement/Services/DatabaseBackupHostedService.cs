using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace WarehouseManagement.Services;

public sealed class DatabaseBackupHostedService : BackgroundService
{
    private readonly IOptionsMonitor<DatabaseBackupOptions> _optionsMonitor;
    private readonly DatabaseBackupService _backupService;
    private readonly ILogger<DatabaseBackupHostedService> _logger;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    [ActivatorUtilitiesConstructor]
    public DatabaseBackupHostedService(
        IOptionsMonitor<DatabaseBackupOptions> optionsMonitor,
        DatabaseBackupService backupService,
        ILogger<DatabaseBackupHostedService> logger)
        : this(optionsMonitor, backupService, logger, null, null)
    {
    }

    public DatabaseBackupHostedService(
        IOptionsMonitor<DatabaseBackupOptions> optionsMonitor,
        DatabaseBackupService backupService,
        ILogger<DatabaseBackupHostedService> logger,
        Func<DateTimeOffset>? utcNowProvider,
        Func<TimeSpan, CancellationToken, Task>? delayAsync)
    {
        _optionsMonitor = optionsMonitor;
        _backupService = backupService;
        _logger = logger;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _delayAsync = delayAsync ?? Task.Delay;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var initial = _optionsMonitor.CurrentValue;
        if (!initial.Enabled)
        {
            _logger.LogInformation(
                "In-app periodic database backup is disabled (DatabaseBackup:Enabled=false). Use appsettings/environment configuration or ops/backup/Invoke-DatabaseBackup.ps1 with Windows Task Scheduler to enable scheduled backups.");
            return;
        }

        _logger.LogInformation(
            "Periodic database backup scheduler started (scheduleGmt7={ScheduleTimeGmt7}, intervalHours={IntervalHours}, retentionDays={RetentionDays}, maxFiles={MaxBackupFiles}).",
            initial.ScheduleTimeGmt7,
            initial.IntervalHours,
            initial.RetentionDays,
            initial.MaxBackupFiles);

        while (!stoppingToken.IsCancellationRequested)
        {
            var options = _optionsMonitor.CurrentValue;
            if (!options.Enabled)
            {
                _logger.LogInformation("Periodic database backup scheduler stopped because DatabaseBackup:Enabled became false.");
                return;
            }

            var nowUtc = _utcNowProvider();
            var nextRunUtc = DatabaseBackupPolicy.GetNextRunUtc(nowUtc, options);
            var delay = nextRunUtc - nowUtc;
            if (delay < TimeSpan.FromSeconds(1))
                delay = TimeSpan.FromSeconds(1);

            _logger.LogInformation(
                "Next scheduled database backup at {NextRunGmt7:yyyy-MM-dd HH:mm:ss} GMT+7.",
                nextRunUtc.ToOffset(DatabaseBackupPolicy.Gmt7Offset));

            try
            {
                await _delayAsync(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var result = await _backupService.RunBackupAsync(cancellationToken: stoppingToken);
                if (!result.Succeeded && !result.SkippedDueToConcurrency)
                {
                    _logger.LogError("Scheduled database backup failed: {Error}", result.ErrorMessage);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError("Unexpected error during scheduled database backup ({ExceptionType}). Host will remain running.", ex.GetType().Name);
            }
        }
    }
}
