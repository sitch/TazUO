using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game.Managers
{
    // The single-click label merger's half of the property list: labels kept beside the
    // server's data and merged into the tooltip at read time.
    public sealed partial class ObjectPropertiesListManager
    {
        // Accumulates single-click label text into a side-cache that survives server-driven Add()
        // calls. Used by ForcedTooltipManager when MergeSingleClickIntoTooltip is on.
        //
        // A single user single-click triggers a *burst* of label packets from the server (one
        // per property line — e.g. "Magic Wand", "[Unidentified]", "Charges: 126"). We accumulate
        // packets that arrive within LABEL_BURST_WINDOW ms of the last one as a single session.
        // The first label of a new burst (gap > window) REPLACES the prior LabelData, so stale
        // state (e.g. "[Unidentified]" after the item is identified, or "Charges: 126" after a
        // charge is consumed) gets cleared on the next click instead of accumulating forever.
        private const uint LABEL_BURST_WINDOW = 250;

        // How far ahead of Time.Ticks a locally bumped revision lies (ms)
        private const uint LOCAL_REVISION_LEAD = 1500;

        public void AddLabel(uint serial, string labelText)
        {
            if (string.IsNullOrEmpty(labelText))
                return;
            labelText = labelText.Trim();
            if (string.IsNullOrEmpty(labelText))
                return;
            if (!_itemsProperties.TryGetValue(serial, out ItemProperty prop))
                return;

            // Don't duplicate text the server's OPL already provides. The shard may pack
            // rich info into either Name or Data, so check both. Normalize whitespace (the
            // server can split logical lines across cliloc segments with "\n" while the
            // single-click label sends them as one string) and ignore case.
            string normalizedLabel = labelText.Replace('\n', ' ');
            if (OplLabelText.NormalizeContains(prop.Name, normalizedLabel) || OplLabelText.NormalizeContains(prop.Data, normalizedLabel))
            {
                // Skipped labels intentionally do NOT advance LastLabelTick — otherwise the
                // next legitimate label in the same server burst would compute a tiny gap and
                // append onto stale LabelData instead of replacing it.
                return;
            }

            // Bracketed charge-summary labels like "[Item Identification : 124]" reuse the
            // spell name + count, but Data has the same count under a different phrasing
            // ("Identification Charges: 124"). When the item is chargeable (Data/Name mentions
            // "Charges"), suppress the bracketed summary — it's redundant. Quality brackets
            // like "[Exceptional/Massive]" don't contain a colon, so this rule leaves them alone.
            if (OplLabelText.IsChargeSummary(labelText) && OplLabelText.IsChargeable(prop.Name, prop.Data))
                return;

            string mergedBefore = prop.MergedData;

            bool newBurst = string.IsNullOrEmpty(prop.LabelData)
                            || (Time.Ticks - prop.LastLabelTick) > LABEL_BURST_WINDOW;

            if (newBurst)
            {
                prop.LabelData = labelText;
            }
            else if (prop.LabelData.IndexOf(labelText) < 0)
            {
                prop.LabelData = prop.LabelData + "\n" + labelText;
            }
            else
            {
                return;
            }

            // Always advanced, even when the merged text turns out unchanged below: the next
            // label of this burst must see a short gap, or it would replace this one.
            prop.LastLabelTick = Time.Ticks;

            // A re-ask whose answer repeats what is already shown (the chest glow asks again
            // every 500 ms while undecided) must not wake the tooltip, the appraisal cache,
            // the OPL event or the item database.
            if (string.Equals(mergedBefore, prop.MergedData, StringComparison.Ordinal))
                return;

            BumpRevision(prop);

            EventSink.InvokeOPLOnReceive(null, new OPLEventArgs(serial, prop.Name, prop.MergedData));

            Item item = _world.Items.Get(serial);
            if (item != null)
            {
                SyncItem(item, prop);
                ItemDatabaseManager.Instance.AddOrUpdateItem(item, _world);
            }
        }

        // The revision a local change to the merged text gets: a little ahead of the clock so
        // Tooltip.Draw re-reads, and never the value it replaces, since a revision is what
        // readers compare to learn that the text changed (Time.Ticks moves once a frame, and a
        // label can follow the name that created the entry within the same one). The next
        // server-driven Add() overwrites it with the server's.
        private static void BumpRevision(ItemProperty prop)
        {
            uint revision = Time.Ticks + LOCAL_REVISION_LEAD;
            prop.Revision = revision == prop.Revision ? revision + 1 : revision;
        }

        // Every write to Item.OPLName/OPLData goes through here, so the item's copy (grid
        // search, autoloot, scavenger, item database, scripts) always reads what the tooltip shows.
        private static void SyncItem(Item item, ItemProperty prop)
        {
            item.OPLName = prop.Name;
            item.OPLData = prop.MergedData;
        }

        // In Mani Ylem mod: drop the lines a fresh click answer no longer carries (a
        // released item's "locked down"). The first label of a click promotes to Name on
        // an item with no OPL yet, and LabelData survives rebroadcasts, so a stale line
        // would otherwise stay in the tooltip and the name for the session. A dropped
        // Name takes the first label line, else the art's name.
        public void StripLines(uint serial, Predicate<string> drop)
        {
            if (!_itemsProperties.TryGetValue(serial, out ItemProperty p))
                return;

            bool changed = false;
            string Strip(string s)
            {
                if (string.IsNullOrEmpty(s) || !drop(s) && s.IndexOf('\n') < 0)
                    return s;
                string[] lines = s.Split('\n');
                List<string> kept = new List<string>(lines.Length);
                foreach (string l in lines)
                    if (!drop(l)) kept.Add(l);
                if (kept.Count == lines.Length)
                    return s;
                changed = true;
                return string.Join("\n", kept);
            }

            p.Data = Strip(p.Data);
            p.LabelData = Strip(p.LabelData);
            if (!string.IsNullOrEmpty(p.Name) && drop(p.Name))
            {
                changed = true;
                string label = p.LabelData;
                if (!string.IsNullOrEmpty(label))
                {
                    int nl = label.IndexOf('\n');
                    p.Name = nl < 0 ? label : label.Substring(0, nl);
                    p.LabelData = nl < 0 ? null : label.Substring(nl + 1);
                }
                else
                {
                    p.Name = _world.Items.Get(serial)?.ItemData.Name ?? string.Empty;
                }
            }
            if (!changed)
                return;

            BumpRevision(p);   // as AddLabel: the tooltip re-reads
            if (_world.Items.Get(serial) is Item item)
                SyncItem(item, p);
        }

        // Case-insensitive substring probe across every text source we hold for an item:
        // the server's Name and Data, plus the single-click LabelData side-cache. Searches the
        // raw fields, so a label line the merged text hides as redundant is still found; both
        // fields it repeats are searched anyway.
        public bool ContainsText(uint serial, string needle)
        {
            if (string.IsNullOrEmpty(needle))
                return false;

            if (!_itemsProperties.TryGetValue(serial, out ItemProperty p))
                return false;

            return Has(p.Name) || Has(p.Data) || Has(p.LabelData);

            bool Has(string haystack) => !string.IsNullOrEmpty(haystack)
                && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
