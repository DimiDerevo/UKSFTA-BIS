using System;
using System.Collections.Generic;

namespace BIS.PBO.Deobfuscator
{
    internal static class ReferencePathHelper
    {
        internal static bool TryResolveAndFormat(
            string rawPath,
            Dictionary<string, string> pathMap,
            string pboPrefix,
            bool skipIdentity,
            bool allowReverseSuffix,
            out string? formatted)
        {
            formatted = null;
            if (string.IsNullOrWhiteSpace(rawPath) || rawPath.StartsWith('#'))
                return false;

            bool hadLeadingSlash = rawPath[0] == '\\' || rawPath[0] == '/';
            char sep = rawPath.Contains('\\') ? '\\' : (rawPath.Contains('/') ? '/' : '\\');

            var normPrefix = pboPrefix.Trim('\\', '/').Replace('\\', '/');
            var trimmed = rawPath.TrimStart('\\', '/').Replace('\\', '/');

            bool hadPboPrefix = !string.IsNullOrEmpty(normPrefix) &&
                trimmed.StartsWith(normPrefix + "/", StringComparison.OrdinalIgnoreCase);

            if (!hadPboPrefix)
            {
                int firstSlash = trimmed.IndexOf('/');
                if (firstSlash > 0)
                {
                    var firstSeg = trimmed.Substring(0, firstSlash);
                    if (!HasTopLevelSegment(pathMap, firstSeg))
                        return false;
                }
            }

            var lookup = hadPboPrefix ? trimmed.Substring(normPrefix.Length + 1) : trimmed;

            string? resolvedRel = null;

            // Direct O(1) lookup
            if (pathMap.TryGetValue(lookup, out var direct) &&
                (!skipIdentity || !string.Equals(direct, lookup, StringComparison.OrdinalIgnoreCase)))
            {
                resolvedRel = direct;
            }

            var (contentDir, contentFile) = SplitDirFile(lookup);

            // Key-suffix fallback
            if (resolvedRel == null)
            {
                foreach (var kvp in pathMap)
                {
                    if (skipIdentity && string.Equals(kvp.Key, kvp.Value, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var (keyDir, keyFile) = SplitDirFile(kvp.Key);
                    if (!contentFile.EndsWith(keyFile, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (keyDir.Length == 0)
                    {
                        if (contentDir.Length != 0)
                            continue;
                    }
                    else if (!string.Equals(contentDir, keyDir, StringComparison.OrdinalIgnoreCase) &&
                             !contentDir.EndsWith("/" + keyDir, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    resolvedRel = kvp.Value;
                    break;
                }
            }

            // Reverse value-suffix fallback (for config suffix-only paths like data/patches/_co.paa)
            if (resolvedRel == null && allowReverseSuffix)
            {
                foreach (var kvp in pathMap)
                {
                    if (skipIdentity && string.Equals(kvp.Key, kvp.Value, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var (valDir, valFile) = SplitDirFile(kvp.Value);
                    if (!valFile.EndsWith(contentFile, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.Equals(valDir, contentDir, StringComparison.OrdinalIgnoreCase))
                        continue;

                    resolvedRel = kvp.Value;
                    break;
                }
            }

            if (resolvedRel == null)
                return false;

            string cleanRel = resolvedRel.TrimStart('\\', '/').Replace('\\', '/');
            if (!string.IsNullOrEmpty(normPrefix) &&
                cleanRel.StartsWith(normPrefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                cleanRel = cleanRel.Substring(normPrefix.Length + 1);
            }
            cleanRel = cleanRel.ToLowerInvariant();

            string rebuilt = hadPboPrefix
                ? $"{normPrefix.ToLowerInvariant()}/{cleanRel}"
                : cleanRel;

            if (hadLeadingSlash)
                rebuilt = "/" + rebuilt;

            if (sep == '\\')
                rebuilt = rebuilt.Replace('/', '\\');

            if (string.Equals(rebuilt, rawPath, StringComparison.Ordinal))
                return false;

            formatted = rebuilt;
            return true;
        }

        private static bool HasTopLevelSegment(Dictionary<string, string> pathMap, string segment)
        {
            foreach (var kvp in pathMap)
            {
                if (FirstSegmentEquals(kvp.Key, segment) || FirstSegmentEquals(kvp.Value, segment))
                    return true;
            }
            return false;
        }

        private static bool FirstSegmentEquals(string path, string segment)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            var norm = path.TrimStart('\\', '/').Replace('\\', '/');
            int slash = norm.IndexOf('/');
            var first = slash >= 0 ? norm.Substring(0, slash) : norm;
            return string.Equals(first, segment, StringComparison.OrdinalIgnoreCase);
        }

        private static (string Dir, string File) SplitDirFile(string path)
        {
            var norm = path.Replace('\\', '/');
            int slash = norm.LastIndexOf('/');
            return slash >= 0
                ? (norm.Substring(0, slash), norm.Substring(slash + 1))
                : ("", norm);
        }
    }
}
