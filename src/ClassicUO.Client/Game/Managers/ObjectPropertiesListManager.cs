using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Network.PacketHandlers.Helpers;
using ClassicUO.Utility;

namespace ClassicUO.Game.Managers
{
    public sealed class ObjectPropertiesListManager
    {
        private readonly Dictionary<uint, ItemProperty> _itemsProperties = new Dictionary<uint, ItemProperty>();
        private readonly World _world;

        public ObjectPropertiesListManager(World world)
        {
            _world = world;
        }

        public void Add(uint serial, uint revision, string name, string data, int namecliloc, int[] clilocs = null)
        {
            if (!_itemsProperties.TryGetValue(serial, out ItemProperty prop))
            {
                prop = new ItemProperty();
                _itemsProperties[serial] = prop;
            }

            // LabelData is left alone: the server's refreshes can arrive unsolicited and overwrite
            // Data, and the single-click-derived property text must survive them.
            prop.Serial = serial;
            prop.Revision = revision;
            prop.Name = name;
            prop.Data = data;
            prop.NameCliloc = namecliloc;
            prop.Clilocs = clilocs;

            EventSink.InvokeOPLOnReceive(null, new OPLEventArgs(serial, name, prop.MergedData));

            Entity ent = _world.Get(serial);
            ent?.OPLUpdated(prop);

            if (ent is Item item)
            {
                SyncItem(item, prop);
                ItemDatabaseManager.Instance.AddOrUpdateItem(item, _world);
            }
        }

        public bool Contains(uint serial)
        {
            if (ProfileManager.CurrentProfile != null && (ProfileManager.CurrentProfile.ForceTooltipsOnOldClients || ProfileManager.CurrentProfile.MergeSingleClickIntoTooltip))
                ForcedTooltipManager.RequestName(_world, serial);

            if (_itemsProperties.TryGetValue(serial, out ItemProperty p))
                return true; //p.Revision != 0;  <-- revision == 0 can contain the name.

            // if we don't have the OPL of this item, let's request it to the server.
            // Original client seems asking for OPL when character is not running.
            // We'll ask OPL when mouse is over an object.
            SharedStore.AddMegaCliLocRequest(serial);

            return false;
        }

        public bool IsRevisionEquals(uint serial, uint revision)
        {
            if (_itemsProperties.TryGetValue(serial, out ItemProperty prop))
            {
                return (revision & ~0x40000000) == prop.Revision || // remove the mask
                       revision == prop.Revision;                   // if mask removing didn't work, try a simple compare.
            }

            return false;
        }

        public bool TryGetRevision(uint serial, out uint revision)
        {
            if (_itemsProperties.TryGetValue(serial, out ItemProperty p))
            {
                revision = p.Revision;

                return true;
            }

            revision = 0;

            return false;
        }

        /// <summary>
        /// The tooltip text of <paramref name="serial"/>: the server's name and the merged body
        /// (its data plus the single-click label lines it does not already say).
        /// </summary>
        public bool TryGetNameAndData(uint serial, out string name, out string data)
        {
            if (_itemsProperties.TryGetValue(serial, out ItemProperty p))
            {
                name = p.Name;
                data = p.MergedData;

                return true;
            }

            name = data = null;

            return false;
        }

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

        public int[] GetClilocs(uint serial)
        {
            if (_itemsProperties.TryGetValue(serial, out ItemProperty p) && p.Clilocs != null)
                return p.Clilocs;

            return [];
        }

        /// <summary>
        /// Checks whether the item, given by serial, has the given <see cref="ClilocValues"/>
        /// </summary>
        /// <param name="serial">The serial of the item to check</param>
        /// <param name="requireAll">Whether all values must be found, rather than any one of them</param>
        /// <param name="values">The values to look for</param>
        /// <returns>
        /// <see langword="true"/> if the item has the given <see cref="ClilocValues"/>, <see langword="false"/> otherwise.
        /// An item whose property list has not been received yet matches nothing, so <paramref name="requireAll"/>
        /// decides the result exactly as it does for an item with an empty list. An empty <paramref name="values"/>
        /// likewise yields <paramref name="requireAll"/>: everything in an empty set is present, nothing in it is.
        /// </returns>
        public bool MatchClilocs(uint serial, bool requireAll, params ReadOnlySpan<ClilocValues> values)
        {
            if (serial == 0)
                return false;

            int[] clilocs = GetClilocs(serial);

            foreach (ClilocValues value in values)
            {
                bool found = false;

                foreach (int cliloc in clilocs)
                {
                    if (cliloc != (int)value)
                        continue;

                    found = true;
                    break;
                }

                if (found != requireAll)
                    return found;
            }

            return requireAll;
        }

        public int GetNameCliloc(uint serial)
        {
            if (_itemsProperties.TryGetValue(serial, out ItemProperty p))
            {
                return p.NameCliloc;
            }

            return 0;
        }

        public ItemPropertiesData TryGetItemPropertiesData(World world, uint serial)
        {
            if (Contains(serial))
                if (world.Items.TryGetValue(serial, out Item item))
                    return new ItemPropertiesData(world, item);
            return null;
        }

        public void Remove(uint serial)
        {
            _itemsProperties.Remove(serial);
            ForcedTooltipManager.Forget(serial);
        }

        public void Clear()
        {
            _itemsProperties.Clear();
            ForcedTooltipManager.ForgetAll();
        }
    }

    public partial class ItemProperty
    {
        public bool IsEmpty => string.IsNullOrEmpty(Name) && string.IsNullOrEmpty(Data) && string.IsNullOrEmpty(LabelData);
        public string Data;
        public string Name;
        // LabelData holds single-click-derived property text that gets merged into the tooltip
        // at read time. Stored separately from Data so server-driven Add() calls don't wipe it.
        public string LabelData;
        // Time.Ticks of the last AddLabel call; used to group same-burst response packets.
        public uint LastLabelTick;
        public uint Revision;
        public uint Serial;
        public int NameCliloc;
        public int[] Clilocs;

        public string CreateData(bool extended) => string.Empty;
    }

    public class ItemPropertiesData
    {
        public readonly bool HasData = false;
        public string Name = "";
        public readonly string RawData = "";
        public readonly uint serial;
        public string[] RawLines;
        public readonly Item item, itemComparedTo;
        public List<SinglePropertyData> singlePropertyData = new List<SinglePropertyData>();

        private World world;

        public ItemPropertiesData(World world, Item item, Item compareTo = null)
        {
            if (item == null)
                return;
            this.world = world;
            this.item = item;
            itemComparedTo = compareTo;

            serial = item.Serial;
            if (world.OPL.TryGetNameAndData(item.Serial, out Name, out RawData))
            {
                Name = Name.Trim();
                HasData = true;
                processData();
            }
        }

        public ItemPropertiesData(string tooltip)
        {
            if (string.IsNullOrEmpty(tooltip))
                return;
            if (tooltip.Contains("\n"))
            {
                Name = tooltip.Substring(0, tooltip.IndexOf("\n"));
                RawData = tooltip.Substring(tooltip.IndexOf("\n") + 1);
            }
            else
            {
                Name = tooltip;
            }
            HasData = true;
            processData();
        }

        private void processData()
        {
            string formattedData = TextBox.ConvertHtmlToFontStashSharpCommand(RawData);

            RawLines = formattedData.Split(new string[] { "\n", "<br>" }, StringSplitOptions.None);

            foreach (string line in RawLines)
            {
                singlePropertyData.Add(new SinglePropertyData(line));
            }

            if (itemComparedTo != null)
            {
                GenComparisonData();
            }
        }

        private void GenComparisonData()
        {
            if (itemComparedTo == null) return;

            var itemPropertiesData = new ItemPropertiesData(world, itemComparedTo);
            if (itemPropertiesData.HasData)
            {
                foreach (SinglePropertyData thisItem in singlePropertyData)
                {
                    foreach (SinglePropertyData secondItem in itemPropertiesData.singlePropertyData)
                    {
                        if (String.Equals(thisItem.Name, secondItem.Name, StringComparison.InvariantCultureIgnoreCase))
                        {
                            if (thisItem.FirstValue.HasValue && secondItem.FirstValue.HasValue)
                            {
                                thisItem.FirstDiff = thisItem.FirstValue.Value - secondItem.FirstValue.Value;
                            }

                            if (thisItem.SecondValue.HasValue && secondItem.SecondValue.HasValue)
                            {
                                thisItem.SecondDiff = thisItem.SecondValue.Value - secondItem.SecondValue.Value;
                            }
                            break;
                        }
                    }
                }
            }
        }

        public bool GenerateComparisonTooltip(ItemPropertiesData comparedTo, out string compiledToolTip)
        {
            if (!HasData)
            {
                compiledToolTip = null;
                return false;
            }

            string finalTooltip = Name + "\n";

            foreach (SinglePropertyData thisItem in singlePropertyData)
            {
                bool foundMatch = false;
                foreach (SinglePropertyData secondItem in comparedTo.singlePropertyData)
                {
                    if (string.Equals(thisItem.Name, secondItem.Name, StringComparison.InvariantCultureIgnoreCase))
                    {
                        foundMatch = true;
                        finalTooltip += thisItem.Name;

                        if (thisItem.FirstValue.HasValue && secondItem.FirstValue.HasValue)
                        {
                            double diff = thisItem.FirstValue.Value - secondItem.FirstValue.Value;
                            finalTooltip += $" {thisItem.FirstValue.Value}";
                            if (diff != 0)
                            {
                                finalTooltip += $"({(diff >= 0 ? "/c[green]+" : "/c[red]")} {diff}/cd)";
                            }
                        }

                        if (thisItem.SecondValue.HasValue && secondItem.SecondValue.HasValue)
                        {
                            double diff = thisItem.SecondValue.Value - secondItem.SecondValue.Value;
                            finalTooltip += $" {thisItem.SecondValue.Value}";
                            if (diff != 0)
                            {
                                finalTooltip += $"({(diff >= 0 ? "/c[green]+" : "/c[red]")}{diff}/cd)";
                            }
                        }

                        finalTooltip += "\n";
                        break;
                    }
                }
                if (!foundMatch)
                    finalTooltip += thisItem.ToString() + "\n";
            }

            compiledToolTip = finalTooltip;
            return true;
        }

        public string CompileTooltip()
        {
            string result = "";

            result += Name + "\n";
            foreach (SinglePropertyData data in singlePropertyData)
                result += $"{data.Name} [{data.FirstValue}] [{data.SecondValue}]\n";

            return result;
        }

        public class SinglePropertyData
        {
            public string OriginalString;
            public string Name = "";
            public double? FirstValue = null;
            public double? SecondValue = null;
            public double FirstDiff = 0;
            public double SecondDiff = 0;

            public SinglePropertyData(string line)
            {
                OriginalString = line;

                // Remove any color tags like /c[#...]
                string cleaned = RegexHelper.GetRegex(@"/c\[[#a-zA-Z0-9]+\]", RegexOptions.IgnoreCase).Replace(line, "").Replace("/cd", "").Trim();

                // Extract numbers
                MatchCollection matches = RegexHelper.GetRegex(@"-?\d+(\.\d+)?").Matches(cleaned);

                if (matches.Count > 0)
                {
                    if (double.TryParse(matches[0].Value, out double firstValue))
                        FirstValue = firstValue;

                    if (matches.Count > 1 && double.TryParse(matches[1].Value, out double secondValue))
                        SecondValue = secondValue;
                }

                // Remove all numbers and symbols from the cleaned string to isolate the name
                Name = RegexHelper.GetRegex(@"[-+]?\d+(\.\d+)?[%]?([- ]*\d+)?", RegexOptions.IgnoreCase).Replace(cleaned, "").Trim();

                // Fallback if something went wrong
                if (string.IsNullOrWhiteSpace(Name))
                    Name = line;
            }

            public override string ToString()
            {
                string output = "";

                if (Name != null)
                    output += Name;

                if (FirstValue.HasValue)
                    output += $" {FirstValue.Value}";

                if (SecondValue.HasValue)
                    output += $" {SecondValue.Value}";

                return output;
            }
        }
    }
}
