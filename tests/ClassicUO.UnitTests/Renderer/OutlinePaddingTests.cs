using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    public class OutlinePaddingTests
    {
        private static (float SrcPos, float SrcSize, float DestPos, float DestSize) Expand(
            float srcPos, float srcSize, float destPos, float destSize, float pad, float textureSize, float destPerTexel)
        {
            OutlinePadding.Expand(ref srcPos, ref srcSize, ref destPos, ref destSize, pad, textureSize, destPerTexel);
            return (srcPos, srcSize, destPos, destSize);
        }

        [Fact]
        public void At_scale_one_a_texel_is_a_pixel_each_side()
        {
            // a 32 texel sprite at texel 64 of a 1024 texture, drawn at x=100
            var r = Expand(64f / 1024, 32f / 1024, 100, 32, 1, 1024, 1);

            Assert.Equal(63f / 1024, r.SrcPos, 6);
            Assert.Equal(34f / 1024, r.SrcSize, 6);
            Assert.Equal(99, r.DestPos);
            Assert.Equal(34, r.DestSize);
        }

        [Fact]
        public void The_destination_grows_by_what_a_texel_covers_on_screen()
        {
            // drawn at twice the size: one texel is two pixels
            var r = Expand(0.5f, 0.03125f, 100, 64, 1, 1024, 2);

            Assert.Equal(98, r.DestPos);
            Assert.Equal(68, r.DestSize);
            Assert.Equal(34f / 1024, r.SrcSize, 6);
        }

        [Fact]
        public void A_flipped_axis_grows_outward_not_inward()
        {
            // negative source and destination widths: the quad runs left from its start
            var r = Expand(96f / 1024, -32f / 1024, 132, -32, 1, 1024, 1);

            Assert.Equal(97f / 1024, r.SrcPos, 6);
            Assert.Equal(-34f / 1024, r.SrcSize, 6);
            Assert.Equal(133, r.DestPos);
            Assert.Equal(-34, r.DestSize);
        }

        [Fact]
        public void No_pad_changes_nothing()
        {
            var r = Expand(0.25f, 0.5f, 10, 20, 0, 1024, 3);

            Assert.Equal((0.25f, 0.5f, 10f, 20f), r);
        }
    }
}
