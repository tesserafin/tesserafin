using System;
using Tesserafin.Controller.Entities;
using Tesserafin.Model.Adoption;

namespace Tesserafin.Adoption;

/// <summary>
/// One record to write.
/// </summary>
/// <param name="Record">The plan record, in category <see cref="AdoptionRecordCategory.Import"/>.</param>
/// <param name="UserId">The Tesserafin account, or <c>null</c> when it could not be used or created.</param>
/// <param name="Item">The Tesserafin item, or <c>null</c> when it no longer exists.</param>
internal sealed record AdoptionPendingRecord(AdoptionPlanRecordDto Record, Guid? UserId, BaseItem? Item);
