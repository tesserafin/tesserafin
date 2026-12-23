using System;
using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Streaming;
using Tesserafin.Model.Configuration;

namespace Tesserafin.Controller.MediaEncoding;

/// <summary>
/// A service for managing media transcoding.
/// </summary>
public interface ITranscodeManager
{
    /// <summary>
    /// Raised once the FFmpeg process of a transcoding job has started, and never for a job whose
    /// process failed to start.
    /// </summary>
    public event EventHandler<TranscodingJob>? TranscodingJobStarted;

    /// <summary>
    /// Get transcoding job.
    /// </summary>
    /// <param name="playSessionId">Playback session id.</param>
    /// <returns>The transcoding job.</returns>
    public TranscodingJob? GetTranscodingJob(string playSessionId);

    /// <summary>
    /// Get transcoding job.
    /// </summary>
    /// <param name="path">Path to the transcoding file.</param>
    /// <param name="type">The <see cref="TranscodingJobType"/>.</param>
    /// <returns>The transcoding job.</returns>
    public TranscodingJob? GetTranscodingJob(string path, TranscodingJobType type);

    /// <summary>
    /// Keeps alive every job of a play session that <paramref name="isCallers"/> accepts. A client
    /// chooses its play session id, so two users' jobs can carry the same one: who owns a job is
    /// asked of each of them.
    /// </summary>
    /// <param name="playSessionId">The play session id the caller named.</param>
    /// <param name="isUserPaused">Whether the caller reports the playback as paused, or null to leave it.</param>
    /// <param name="isCallers">Whether a job is the caller's to ping. Asked once per job.</param>
    void PingTranscodingJobs(string playSessionId, bool? isUserPaused, Func<TranscodingJob, bool> isCallers);

    /// <summary>
    /// Stops every job of a play session that <paramref name="isCallers"/> accepts, and no job that
    /// replaces one of them meanwhile.
    /// </summary>
    /// <param name="playSessionId">The play session id the caller named.</param>
    /// <param name="isCallers">Whether a job is the caller's to stop. Asked once per job.</param>
    /// <returns>
    /// A task that completes when the processes are stopped, and fails if one could not be. The
    /// jobs' files are removed afterwards and are not waited for.
    /// </returns>
    Task StopTranscodingJobs(string playSessionId, Func<TranscodingJob, bool> isCallers);

    /// <summary>
    /// Stops the job writing to <paramref name="path"/>, if it is still the one
    /// <paramref name="generation"/> names. The path derives from what a client sends, so the
    /// generation says which job the caller was found to own.
    /// </summary>
    /// <param name="path">The job's output path.</param>
    /// <param name="type">The job type.</param>
    /// <param name="generation">The <see cref="TranscodingJob.Generation"/> of that job.</param>
    /// <param name="deleteFiles">Whether the job's files are removed.</param>
    /// <returns>A task that completes when the job is stopped, or at once when it is no longer there.</returns>
    Task StopTranscodingJob(string path, TranscodingJobType type, long generation, Func<string, bool> deleteFiles);

    /// <summary>
    /// Gets the encoding options a new command must be built with for this media source: the
    /// configured ones, without hardware acceleration when a failure since the server started showed
    /// that the hardware, or this source on it, cannot work. The configuration itself is not changed.
    /// </summary>
    /// <param name="mediaSourceId">The media source the command is for, when known.</param>
    /// <returns>The options to build with.</returns>
    EncodingOptions GetEffectiveEncodingOptions(string? mediaSourceId);

    /// <summary>
    /// Gets what is known about the failure of the job writing to <paramref name="path"/>, when
    /// that job ended on its own with one and has not been replaced or removed since.
    /// </summary>
    /// <param name="path">The job's output path.</param>
    /// <param name="type">The job type.</param>
    /// <returns>The failure, or <see langword="null"/>.</returns>
    TranscodeFailure? GetTranscodeFailure(string path, TranscodingJobType type);

    /// <summary>
    /// Report the transcoding progress to the session manager.
    /// </summary>
    /// <param name="job">The <see cref="TranscodingJob"/> of which the progress will be reported.</param>
    /// <param name="state">The <see cref="StreamState"/> of the current transcoding job.</param>
    /// <param name="transcodingPosition">The current transcoding position.</param>
    /// <param name="framerate">The framerate of the transcoding job.</param>
    /// <param name="percentComplete">The completion percentage of the transcode.</param>
    /// <param name="bytesTranscoded">The number of bytes transcoded.</param>
    /// <param name="bitRate">The bitrate of the transcoding job.</param>
    public void ReportTranscodingProgress(
        TranscodingJob job,
        StreamState state,
        TimeSpan? transcodingPosition,
        float? framerate,
        double? percentComplete,
        long? bytesTranscoded,
        int? bitRate);

    /// <summary>
    /// Starts FFMpeg.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="outputPath">The output path.</param>
    /// <param name="command">The fully captured invocation.</param>
    /// <param name="userId">The user id.</param>
    /// <param name="transcodingJobType">The <see cref="TranscodingJobType"/>.</param>
    /// <param name="cancellationTokenSource">The cancellation token source.</param>
    /// <returns>Task.</returns>
    public Task<TranscodingJob> StartFfMpeg(
        StreamState state,
        string outputPath,
        FfmpegCommand command,
        Guid userId,
        TranscodingJobType transcodingJobType,
        CancellationTokenSource cancellationTokenSource);

    /// <summary>
    /// Called when [transcode begin request].
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="type">The type.</param>
    /// <returns>The <see cref="TranscodingJob"/>.</returns>
    public TranscodingJob? OnTranscodeBeginRequest(string path, TranscodingJobType type);

    /// <summary>
    /// Called when [transcode end].
    /// </summary>
    /// <param name="job">The transcode job.</param>
    public void OnTranscodeEndRequest(TranscodingJob job);

    /// <summary>
    /// Transcoding lock.
    /// </summary>
    /// <param name="outputPath">The output path of the transcoded file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An <see cref="IDisposable"/>.</returns>
    ValueTask<IDisposable> LockAsync(string outputPath, CancellationToken cancellationToken);
}
