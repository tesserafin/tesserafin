#pragma warning disable CS1591

using System.Threading;
using System.Threading.Tasks;
using Tesserafin.Controller.Entities;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Library;

/// <summary>Prepares detached image changes; callers explicitly commit or discard each update.</summary>
public interface IItemImageService
{
    /// <summary>Prepares image localization, validation, dimensions and BlurHash.</summary>
    /// <param name="item">The item whose published image snapshot is captured after admission.</param>
    /// <param name="forceUpdate">Whether to reread current local image properties.</param>
    /// <param name="notify">Whether the commit publishes an image-change notification.</param>
    /// <param name="cancellationToken">Preparation and admission cancellation.</param>
    /// <returns>A single-use update to commit or discard.</returns>
    Task<IItemImageUpdate> PrepareRefreshAsync(BaseItem item, bool forceUpdate, bool notify, CancellationToken cancellationToken);

    /// <summary>Prepares the current image at a type/index for local delivery.</summary>
    /// <param name="item">The item.</param>
    /// <param name="image">The requested image type.</param>
    /// <param name="imageIndex">The index within that type.</param>
    /// <param name="removeOnFailure">Whether to prepare removal after all URLs are permanently rejected.</param>
    /// <param name="cancellationToken">Preparation and admission cancellation.</param>
    /// <returns>A single-use update; committing a rejected image propagates its failure after any removal.</returns>
    Task<IItemImageUpdate> PrepareLocalImageAsync(BaseItem item, ItemImageInfo image, int imageIndex, bool removeOnFailure, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the image at a type/index. Its row is removed first; a local file is deleted only
    /// after that commit, so a failed commit never leaves a row pointing at a deleted file.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The image type.</param>
    /// <param name="index">The index within that type; an absent image is a no-op.</param>
    /// <param name="cancellationToken">Admission cancellation and cancellation before the row transaction begins.</param>
    /// <returns>A task completing once the row is removed and the file deletion was attempted.</returns>
    Task DeleteImageAsync(BaseItem item, ImageType type, int index, CancellationToken cancellationToken);

    /// <summary>
    /// Swaps the files of two local images of a type that allows several images. The rows keep their
    /// paths; their dimensions are invalidated so the next refresh rereads them. If the commit fails
    /// the files are swapped back.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The image type.</param>
    /// <param name="index1">The first index within that type.</param>
    /// <param name="index2">The second index within that type.</param>
    /// <param name="cancellationToken">Admission cancellation and cancellation before the row transaction begins.</param>
    /// <returns>A task; an absent or remote image is a no-op.</returns>
    Task SwapImagesAsync(BaseItem item, ImageType type, int index1, int index2, CancellationToken cancellationToken);
}
