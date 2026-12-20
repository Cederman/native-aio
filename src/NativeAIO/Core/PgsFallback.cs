using System;
using System.Collections.Generic;

namespace NativeAIO.Core
{
    // Au plus un autre index parmi les remux déjà sondés du même épisode.
    static class PgsFallback
    {
        static int Pictures(Source s, Uri server)
        {
            SourceExtension info = s?.Aio;
            if (info?.Cached != true || info.Service != "aiostreams" || info.Type != "usenet"
                || info.MediaInfoQuality != "probe" || info.Quality != "BluRay REMUX"
                || string.IsNullOrEmpty(info.Resolution) || s.IsInfiniteStream || s.Light
                || s.Container != "mkv" || !(s.RunTimeTicks > 0) || s.MediaStreams == null
                || !Uri.TryCreate(s.Path, UriKind.Absolute, out Uri path)
                || path.Scheme != server.Scheme || path.Authority != server.Authority || path.UserInfo != ""
                || !path.AbsolutePath.StartsWith("/api/v1/debrid/playback/", StringComparison.Ordinal)) return 0;
            int count = 0;
            foreach (MediaStream m in s.MediaStreams)
            {
                if (m?.Type != "Subtitle" || m.IsExternal) continue;
                if (m.Codec != "hdmv_pgs_subtitle" && m.Codec != "pgssub" && m.Codec != "pgs") return 0;
                count++;
            }
            return count;
        }

        public static string Candidate(string origin, Source current, List<Source> versions)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri server)) return null;
            int count = Pictures(current, server);
            if (count == 0) return null;
            string candidate = null;
            foreach (Source s in versions)
            {
                if (s == current || s?.Path == current.Path) continue;
                int other = Pictures(s, server);
                if (other == 0 || current.Aio.Resolution != s.Aio.Resolution
                    || Math.Abs(s.RunTimeTicks.Value - current.RunTimeTicks.Value) > TimeSpan.TicksPerSecond / 2) continue;
                // Deux remux avec les mêmes pistes ont souvent le même index incomplet.
                if (other != count) return s.Path;
                if (candidate == null) candidate = s.Path;
            }
            return candidate;
        }
    }
}
