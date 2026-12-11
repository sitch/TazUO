// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Text;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game.Managers
{
    /// <summary>Chat commands for the item appraisal.</summary>
    internal static class AppraisalCommands
    {
        /// <summary>
        /// Registers <c>appraise</c>: writes every item whose graphic is a rare graphic, or
        /// that resolved as rare, to Data/Client/appraise_dump.txt, so a mismatch between
        /// "is a rare graphic" and "resolved as rare" shows instead of being guessed at.
        /// </summary>
        /// <param name="world">The world the command reads.</param>
        /// <param name="register">The command manager's Register.</param>
        public static void Register(World world, Action<string, Action<string[]>> register) =>
            register("appraise", _ => DumpRares(world));

        private static void DumpRares(World world)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (var kv in world.Items)
            {
                Item it = kv.Value;
                if (it == null || it.IsDestroyed) continue;
                bool gfxRare = AppraisalPalette.IsRare(it.Graphic);
                ItemAppraisal.Result r = ItemAppraisal.Appraise(world, it.Serial);
                if (!gfxRare && !r.Rare) continue;
                bool opl = world.OPL.TryGetNameAndData(it.Serial, out string nm, out _);
                sb.AppendFormat(
                    "0x{0:X8} gfx=0x{1:X4} gfxRare={2} rare={3} grade={4} resultGfx=0x{5:X4} outline={6} kind={7} opl={8} crate={9} seed={10}/{11}/{12} bonus={13} label={14} flags={16} fixed={17} name={15}\n",
                    it.Serial, it.Graphic, gfxRare, r.Rare, r.Grade, r.Graphic,
                    r.Outline.HasValue, r.Kind, opl, r.RareContainer,
                    r.SeedColor ?? r.Bonsai ?? "", r.SeedTier, r.PlantType,
                    r.BonusLabel ?? "", r.Label ?? "", nm ?? "", it.Flags, r.Fixed);
                n++;
            }
            sb.AppendFormat("enabled={0} paletteCount={1}\n", ItemAppraisal.Enabled, AppraisalPalette.RareGraphicCount);
            try
            {
                File.WriteAllText(Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client", "appraise_dump.txt"), sb.ToString());
                GameActions.Print(world, $"appraise: wrote {n} rows to Data/Client/appraise_dump.txt");
            }
            catch (Exception ex)
            {
                GameActions.Print(world, "appraise failed: " + ex.Message);
            }
        }
    }
}
