// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// The text drawn over highlighted items, creatures, traps and teleport spots, as
    /// one <see cref="RenderedText"/> per (text, hue), kept while it is still being drawn.
    /// Main thread only. It owns textures, so <see cref="Clear"/> runs when the world
    /// unloads (<see cref="ItemAppraisal.ClearCache"/>).
    /// </summary>
    internal static class HighlightLabels
    {
        /// <summary>Frames between sweeps for labels nobody has drawn lately.</summary>
        private const uint SWEEP_EVERY_FRAMES = 120;
        /// <summary>A label unused this many frames is destroyed.</summary>
        private const uint IDLE_FRAMES = 240;

        private static readonly Dictionary<(string Text, ushort Hue), (RenderedText Text, uint Used)> _labels = new();
        private static readonly List<(string, ushort)> _scratch = new();
        private static uint _frame;

        /// <summary>The label for a text and hue, drawn this frame.</summary>
        public static RenderedText Get(string text, ushort hue)
        {
            if (!_labels.TryGetValue((text, hue), out var entry) || entry.Text.IsDestroyed)
                entry.Text = RenderedText.Create(text, hue, 0xFF, true, FontStyle.BlackBorder);
            entry.Used = _frame;
            _labels[(text, hue)] = entry;
            return entry.Text;
        }

        /// <summary>Counts a frame; call once as the frame's highlights are collected.</summary>
        public static void BeginFrame() => _frame++;

        /// <summary>Destroys labels that have gone unused for a few seconds.</summary>
        public static void Sweep()
        {
            if (_frame % SWEEP_EVERY_FRAMES != 0 || _labels.Count == 0)
                return;

            _scratch.Clear();
            foreach (var label in _labels)
                if (_frame - label.Value.Used > IDLE_FRAMES)
                    _scratch.Add(label.Key);
            foreach ((string, ushort) key in _scratch)
            {
                _labels[key].Text.Destroy();
                _labels.Remove(key);
            }
        }

        public static void Clear()
        {
            foreach (var label in _labels.Values)
                label.Text.Destroy();
            _labels.Clear();
        }
    }
}
