using ClassicUO.Game.Managers;

namespace ClassicUO.UnitTests.Game.Managers
{
    /// <summary>Builds an appraisal the way the cache does, for the appraisal tests.</summary>
    internal static class AppraisalTestKit
    {
        // Every World a test builds stays subscribed to the static EventSink.OPLOnReceive, so an
        // OPL add in any later test reaches every earlier world, and one holding an item of the
        // same serial answers it (DurabilityManager touches the UI, main thread only). Items made
        // here live in a range no other test uses: 0x40000001 is LegionApiStopTests'.
        public const uint FirstSerial = 0x7A000000;

        // Name is set by the cache from the OPL (name + first data line), not by Parse.
        public static ItemAppraisal.Result Graded(string text, ushort graphic = 0, ushort hue = 0,
            bool onGround = false, bool isFixed = false)
        {
            var r = ItemAppraisal.Parse(text);
            r.Fixed = isFixed;
            string[] lines = text.Split('\n');
            r.Name = lines.Length > 1 ? lines[0] + "\n" + lines[1] : lines[0];
            r.Graphic = graphic;
            r.Hue = hue;
            r.OnGround = onGround;
            return ItemAppraisal.Recolor(r);
        }
    }
}
