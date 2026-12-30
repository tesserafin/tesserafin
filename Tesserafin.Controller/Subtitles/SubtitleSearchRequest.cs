#nullable disable

#pragma warning disable CS1591

using System;
using System.Collections.Generic;
using Tesserafin.Controller.Providers;
using Tesserafin.Model.Entities;

namespace Tesserafin.Controller.Subtitles
{
    public class SubtitleSearchRequest : IHasProviderIds
    {
        public SubtitleSearchRequest()
        {
            SearchAllProviders = true;
            ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public string Language { get; set; }

        public string TwoLetterISOLanguageName { get; set; }

        public VideoContentType ContentType { get; set; }

        public string MediaPath { get; set; }

        public string SeriesName { get; set; }

        public string Name { get; set; }

        public int? IndexNumber { get; set; }

        public int? IndexNumberEnd { get; set; }

        public int? ParentIndexNumber { get; set; }

        public int? ProductionYear { get; set; }

        public long? RuntimeTicks { get; set; }

        public bool IsPerfectMatch { get; set; }

        public Dictionary<string, string> ProviderIds { get; set; }

        public bool SearchAllProviders { get; set; }

        public bool IsAutomated { get; set; }
    }
}
