namespace ClassicUO.Game.Managers
{
    public partial class ItemProperty
    {
        // What a merged text was built from. Immutable and swapped whole, so a reader on
        // another thread sees a consistent pair.
        private sealed class MergedSnapshot(string name, string data, string label, string merged)
        {
            public readonly string Name = name;
            public readonly string Data = data;
            public readonly string Label = label;
            public readonly string Merged = merged;
        }

        // LabelData holds single-click-derived property text that gets merged into the tooltip
        // at read time. Stored separately from Data so server-driven Add() calls don't wipe it.
        public string LabelData;
        // Time.Ticks of the last AddLabel call; used to group same-burst response packets.
        public uint LastLabelTick;

        private MergedSnapshot _merged;

        /// <summary>
        /// The tooltip body: <see cref="Data"/> plus the <see cref="LabelData"/> lines it does not
        /// already say. Rebuilt only when <see cref="Name"/>, <see cref="Data"/> or
        /// <see cref="LabelData"/> is assigned a different string; draw paths read it per item per frame.
        /// </summary>
        internal string MergedData
        {
            get
            {
                MergedSnapshot snapshot = _merged;

                // Strings are immutable, so the same reference is the same text; a new string
                // with the same text only costs one rebuild.
                if (snapshot != null
                    && ReferenceEquals(snapshot.Name, Name)
                    && ReferenceEquals(snapshot.Data, Data)
                    && ReferenceEquals(snapshot.Label, LabelData))
                    return snapshot.Merged;

                string name = Name, data = Data, label = LabelData;
                string merged = OplLabelText.Merge(name, data, label);
                _merged = new MergedSnapshot(name, data, label, merged);

                return merged;
            }
        }
    }
}
