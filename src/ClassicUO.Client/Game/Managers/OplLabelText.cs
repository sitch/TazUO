using System;
using System.Text;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// The text rules of the single-click label merger: which label lines repeat what the
    /// server's own property list already says, and the tooltip text that results.
    /// Pure and stateless.
    /// </summary>
    internal static class OplLabelText
    {
        /// <summary>
        /// The tooltip body: the server's <paramref name="data"/> followed by the label lines
        /// the server's name and data do not already say.
        /// </summary>
        /// <returns>The merged text; <paramref name="data"/> itself when no label line survives</returns>
        public static string Merge(string name, string data, string labelData)
        {
            string label = FilterRedundantLabelLines(labelData, data, name);

            if (string.IsNullOrEmpty(label))
                return data;

            return string.IsNullOrEmpty(data) ? label : data + "\n" + label;
        }

        // Run at read time (not write time) so a label stored before the server's data fully
        // populated is suppressed once the data fills in.
        private static string FilterRedundantLabelLines(string labelData, string data, string name)
        {
            if (string.IsNullOrEmpty(labelData)) return labelData;

            bool chargeable = IsChargeable(name, data);
            string normalizedName = NormalizeHaystack(name);
            string normalizedData = NormalizeHaystack(data);

            var keep = new StringBuilder();
            foreach (string raw in labelData.Split('\n'))
            {
                string line = raw.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                // Charge-summary lines like "[Item Identification : 124]" duplicate the
                // "Charges:" line already in Data on chargeable items.
                if (chargeable && IsChargeSummary(line))
                    continue;

                // Skill-fail messages like "This lock cannot be picked by normal means"
                // sometimes ended up in LabelData on older builds. Strip them at read
                // time so previously-polluted chests stop showing the line in their
                // tooltip after the user upgrades. (New writes are filtered at AddLabel
                // by the ForcedTooltipManager puzzle-detect path.)
                if (PickedChestRegistry.IsPuzzleLockFailMessage(line))
                    continue;

                // The literal label or its bracket-stripped form is already in Name/Data.
                if (ContainsLine(normalizedName, line) || ContainsLine(normalizedData, line))
                    continue;

                if (keep.Length > 0) keep.Append('\n');
                keep.Append(line);
            }

            return keep.Length == 0 ? null : keep.ToString();
        }

        /// <summary>Whether the server's name or data mentions charges</summary>
        public static bool IsChargeable(string name, string data) =>
            (data?.IndexOf("Charges", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0
            || (name?.IndexOf("Charges", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

        /// <summary>
        /// Whether <paramref name="line"/> is a bracketed summary with an internal colon, like
        /// "[Item Identification : 124]". Quality brackets like "[Exceptional/Massive]" have
        /// no colon and are not one.
        /// </summary>
        public static bool IsChargeSummary(string line) =>
            line.Length >= 4 && line[0] == '[' && line[line.Length - 1] == ']' && line.Contains(':');

        /// <summary>
        /// Whether <paramref name="haystack"/> says <paramref name="needle"/>, ignoring case and
        /// line breaks (the server splits one logical line over cliloc segments, the label sends
        /// it whole), also by its bracket-stripped form.
        /// </summary>
        public static bool NormalizeContains(string haystack, string needle) =>
            ContainsLine(NormalizeHaystack(haystack), needle);

        private static string NormalizeHaystack(string haystack) =>
            string.IsNullOrEmpty(haystack) ? haystack : haystack.Replace('\n', ' ').Replace("<br>", " ");

        private static bool ContainsLine(string normalizedHaystack, string needle)
        {
            if (string.IsNullOrEmpty(normalizedHaystack) || string.IsNullOrEmpty(needle))
                return false;

            if (normalizedHaystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            // The shard often sends bracketed summary labels like "[Lizardman Slaughter]" or
            // "[Item Identification : 124]" where the unbracketed property already appears in
            // Data ("Lizardman Slaughter") or Name. Try matching the bracket-stripped form too.
            string trimmedNeedle = needle.Trim();
            if (trimmedNeedle.Length >= 2 && trimmedNeedle[0] == '[' && trimmedNeedle[trimmedNeedle.Length - 1] == ']')
            {
                string inner = trimmedNeedle.Substring(1, trimmedNeedle.Length - 2).Trim();
                if (inner.Length > 0 && normalizedHaystack.IndexOf(inner, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }
    }
}
