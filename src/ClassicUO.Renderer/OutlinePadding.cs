using System;

namespace ClassicUO.Renderer
{
    /// <summary>
    /// Room for an outline to draw at the edge of a sprite that fills its source rectangle.
    /// </summary>
    public static class OutlinePadding
    {
        /// <summary>
        /// Grows one axis of an outline quad by <paramref name="texelPad"/> source texels on
        /// each side: the source rectangle by that many texels, the destination by as many
        /// pixels as they cover on screen, so the quad still maps texel to pixel at any scale.
        /// A negative size (a flipped axis) grows outward from its start the same way.
        /// </summary>
        /// <param name="sourcePos">Source start, in 0..1 texture space.</param>
        /// <param name="sourceSize">Source extent in 0..1 texture space; negative when flipped.</param>
        /// <param name="destPos">Destination start, in pixels.</param>
        /// <param name="destSize">Destination extent in pixels; negative when flipped.</param>
        /// <param name="texelPad">Texels to add each side.</param>
        /// <param name="textureSize">Texture size in texels on this axis.</param>
        /// <param name="destPerTexel">Pixels one texel covers on screen.</param>
        public static void Expand(
            ref float sourcePos,
            ref float sourceSize,
            ref float destPos,
            ref float destSize,
            float texelPad,
            float textureSize,
            float destPerTexel
        )
        {
            float uv = texelPad / textureSize * (sourceSize < 0f ? -1f : 1f);
            sourcePos -= uv;
            sourceSize += 2f * uv;

            float px = texelPad * Math.Abs(destPerTexel) * (destSize < 0f ? -1f : 1f);
            destPos -= px;
            destSize += 2f * px;
        }
    }
}
