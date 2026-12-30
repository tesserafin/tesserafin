using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Model.Activity;
using Tesserafin.Model.Globalization;
using Tesserafin.Model.Tasks;

namespace Tesserafin.Server.Core.ScheduledTasks.Tasks;

/// <summary>
/// Deletes old activity log entries.
/// </summary>
public class CleanActivityLogTask : IScheduledTask, IConfigurableScheduledTask
{
    private const int RetentionDays = 30;

    private readonly ILocalizationManager _localization;
    private readonly IActivityManager _activityManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CleanActivityLogTask"/> class.
    /// </summary>
    /// <param name="localization">Instance of the <see cref="ILocalizationManager"/> interface.</param>
    /// <param name="activityManager">Instance of the <see cref="IActivityManager"/> interface.</param>
    public CleanActivityLogTask(
        ILocalizationManager localization,
        IActivityManager activityManager)
    {
        _localization = localization;
        _activityManager = activityManager;
    }

    /// <inheritdoc />
    public string Name => _localization.GetLocalizedString("TaskCleanActivityLog");

    /// <inheritdoc />
    public string Key => "CleanActivityLog";

    /// <inheritdoc />
    public string Description => _localization.GetLocalizedString("TaskCleanActivityLogDescription");

    /// <inheritdoc />
    public string Category => _localization.GetLocalizedString("TasksMaintenanceCategory");

    /// <inheritdoc />
    public bool IsHidden => false;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => true;

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        return _activityManager.CleanAsync(DateTime.UtcNow.AddDays(-RetentionDays));
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(24).Ticks
        };
    }
}
