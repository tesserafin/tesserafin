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
/// <param name="introFinder">Finds the intros.</param>
public class FindIntrosTask(ILocalizationManager localization, IIntroFinder introFinder) : IScheduledTask
{
    /// <inheritdoc/>
    public string Name => localization.GetLocalizedString("TaskFindIntros");

    /// <inheritdoc/>
    public string Description => localization.GetLocalizedString("TaskFindIntrosDescription");

    /// <inheritdoc/>
    public string Category => localization.GetLocalizedString("TasksLibraryCategory");

    /// <inheritdoc/>
    public string Key => "FindIntros";

    /// <inheritdoc/>
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => introFinder.FindAsync(progress, cancellationToken);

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
