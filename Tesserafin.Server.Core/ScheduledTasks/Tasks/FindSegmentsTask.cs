using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.MediaSegments;
using Tesserafin.Model.Globalization;
using Tesserafin.Model.Tasks;

namespace Tesserafin.Server.Core.ScheduledTasks.Tasks;

/// <summary>
/// Finds the intros of the new episodes.
/// </summary>
/// <param name="localization">The localization manager.</param>
/// <param name="segmentFinder">Finds the intros.</param>
public class FindSegmentsTask(ILocalizationManager localization, ISegmentFinder segmentFinder) : IScheduledTask
{
    /// <inheritdoc/>
    public string Name => localization.GetLocalizedString("TaskFindSegments");

    /// <inheritdoc/>
    public string Description => localization.GetLocalizedString("TaskFindSegmentsDescription");

    /// <inheritdoc/>
    public string Category => localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc/>
    public string Key => "FindSegments";

    /// <inheritdoc/>
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => segmentFinder.FindAsync(progress, cancellationToken);

    /// <inheritdoc/>
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        // It costs next to nothing when no episode is new.
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(2).Ticks
        };
    }
}
