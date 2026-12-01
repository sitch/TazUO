// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    internal enum TeleportVerdict : byte
    {
        Ok,
        TooFar,
        NoSight,
        Blocked,
        House,
    }

    internal enum TeleportPieceKind : byte
    {
        /// <summary>A map static or a multi tile: the server reads both as static tiles.</summary>
        Static,
        Item,
        Mobile,
    }

    /// <summary>One thing standing on a tile, as the server's fit and sight tests see it.</summary>
    internal readonly struct TeleportPiece
    {
        public TeleportPiece(TeleportPieceKind kind, int z, int height, bool surface, bool impassable, bool bridge, bool stopsSight, bool movable)
        {
            Kind = kind;
            Z = z;
            Height = height;
            Surface = surface;
            Impassable = impassable;
            Bridge = bridge;
            StopsSight = stopsSight;
            Movable = movable;
        }

        public readonly TeleportPieceKind Kind;
        public readonly int Z;
        public readonly int Height;
        public readonly bool Surface;
        public readonly bool Impassable;
        public readonly bool Bridge;
        /// <summary>Window or NoShoot flag.</summary>
        public readonly bool StopsSight;
        public readonly bool Movable;

        /// <summary>ItemData.CalcHeight: a stair is stood on halfway up.</summary>
        public int CalcHeight => Bridge ? Height / 2 : Height;

        /// <summary>Where a target on this piece puts the caster (SpellHelper.GetSurfaceTop).</summary>
        public int DestinationZ => Kind != TeleportPieceKind.Mobile && Surface ? Z + CalcHeight : Z;

        /// <summary>The height line of sight is drawn to (Map.GetPoint).</summary>
        public int AimZ => Kind == TeleportPieceKind.Mobile ? Z + TeleportRules.EYE : Z + Height / 2 + 1;
    }

    /// <summary>What the rules read of the world; a test can stand in for the map.</summary>
    internal interface ITeleportWorld
    {
        /// <summary>The land cell's own Z (its top corner).</summary>
        int LandZ(int x, int y);
        ushort LandId(int x, int y);
        bool LandImpassable(int x, int y);
        IReadOnlyList<TeleportPiece> Pieces(int x, int y);
        /// <summary>Whether a teleport to the tile lands in a house (or on a multi's deck).</summary>
        bool House(int x, int y);
    }

    /// <summary>
    /// In Mani Ylem mod: the server's own tests for a Teleport destination, ported from RunUO:
    /// Teleport.Target, SpellHelper.GetSurfaceTop and CheckMulti, Map.GetAverageZ, CanFit,
    /// GetPoint and LineOfSight. Pure, so the port is unit-tested away from the client.
    /// </summary>
    internal static class TeleportRules
    {
        /// <summary>Target range before Mondain's Legacy (Core.ML ? 11 : 12).</summary>
        public const int RANGE = 12;
        /// <summary>Eye height over the feet.</summary>
        public const int EYE = 14;
        public const int BODY = 16;
        private const int MAX_PATH = 256;
        private const ushort INVALID_LAND = 0x244;

        /// <summary>Land the server treats as not there: caves and void.</summary>
        public static bool IsIgnoredLand(ushort id) => id == 2 || id == 0x1DB || (id >= 0x1AE && id <= 0x1B5);

        public static void AverageZ(ITeleportWorld w, int x, int y, out int low, out int avg, out int top)
        {
            int zTop = w.LandZ(x, y);
            int zLeft = w.LandZ(x, y + 1);
            int zRight = w.LandZ(x + 1, y);
            int zBottom = w.LandZ(x + 1, y + 1);

            low = Math.Min(Math.Min(zTop, zLeft), Math.Min(zRight, zBottom));
            top = Math.Max(Math.Max(zTop, zLeft), Math.Max(zRight, zBottom));
            avg = Math.Abs(zTop - zBottom) > Math.Abs(zLeft - zRight)
                ? (zLeft + zRight) >> 1
                : (zTop + zBottom) >> 1;
        }

        /// <summary>Map.CanSpawnMobile: a 16-high body fits at z, and something there holds it up.</summary>
        public static bool CanFit(ITeleportWorld w, int x, int y, int z)
        {
            bool surface = false;
            AverageZ(w, x, y, out int low, out int avg, out _);
            bool ignored = IsIgnoredLand(w.LandId(x, y));
            bool landImpassable = w.LandImpassable(x, y);

            if (landImpassable && avg > z && z + BODY > low)
                return false;
            if (!landImpassable && z == avg && !ignored)
                surface = true;

            IReadOnlyList<TeleportPiece> pieces = w.Pieces(x, y);

            for (int i = 0; i < pieces.Count; i++)
            {
                TeleportPiece p = pieces[i];

                if (p.Kind == TeleportPieceKind.Mobile)
                {
                    if (p.Z + BODY > z && z + BODY > p.Z)
                        return false;
                    continue;
                }

                if ((p.Surface || p.Impassable) && p.Z + p.CalcHeight > z && z + BODY > p.Z)
                    return false;
                if (p.Surface && !p.Impassable && z == p.Z + p.CalcHeight && (p.Kind != TeleportPieceKind.Item || !p.Movable))
                    surface = true;
            }

            return surface;
        }

        /// <summary>Teleport to (x, y, destZ), aimed at (x, y, aimZ), from feet at (px, py, pz). In the server's order.</summary>
        public static TeleportVerdict Judge(ITeleportWorld w, int px, int py, int pz, int x, int y, int destZ, int aimZ)
        {
            if (Math.Max(Math.Abs(x - px), Math.Abs(y - py)) > RANGE)
                return TeleportVerdict.TooFar;
            if (!LineOfSight(w, px, py, pz + EYE, x, y, aimZ))
                return TeleportVerdict.NoSight;
            if (!CanFit(w, x, y, destZ))
                return TeleportVerdict.Blocked;
            return w.House(x, y) ? TeleportVerdict.House : TeleportVerdict.Ok;
        }

        /// <summary>
        /// Map.LineOfSight(Point3D, Point3D): the line walked in 3D unit steps from its lower
        /// end (by x, then y, then z), rounding half to even; a point is blocked by land whose
        /// corners span it (or begin just over it), or by a window or no-shoot piece that spans it.
        /// The end tile is exempt
        /// from whatever the aim itself sits in.
        /// </summary>
        public static bool LineOfSight(ITeleportWorld w, int ox, int oy, int oz, int dx, int dy, int dz)
        {
            int endX = dx, endY = dy, endZ = dz, endTop = dz + 1;

            if (ox > dx || (ox == dx && oy > dy) || (ox == dx && oy == dy && oz > dz))
            {
                (ox, dx) = (dx, ox);
                (oy, dy) = (dy, oy);
                (oz, dz) = (dz, oz);
            }

            if (ox == dx && oy == dy && oz == dz)
                return true;

            double xd = dx - ox, yd = dy - oy, zd = dz - oz;
            double length = Math.Sqrt(xd * xd + yd * yd + zd * zd);
            double run = (float)xd / length, rise = (float)yd / length, climb = (float)zd / length;
            double x = ox, y = oy, z = oz;
            int lastX = int.MinValue, lastY = 0, lastZ = 0;

            for (int n = 0; n < MAX_PATH && Between(x, dx, ox) && Between(y, dy, oy) && Between(z, dz, oz); n++)
            {
                int ix = (int)Math.Round(x), iy = (int)Math.Round(y), iz = (int)Math.Round(z);

                if (ix != lastX || iy != lastY || iz != lastZ)
                {
                    if (Blocked(w, ix, iy, iz, endX, endY, endZ, endTop))
                        return false;
                    (lastX, lastY, lastZ) = (ix, iy, iz);
                }

                x += run;
                y += rise;
                z += climb;
            }

            return (lastX == dx && lastY == dy && lastZ == dz) || !Blocked(w, dx, dy, dz, endX, endY, endZ, endTop);
        }

        private static bool Between(double v, int a, int b) => v > Math.Min(a, b) - 0.5 && v < Math.Max(a, b) + 0.5;

        private static bool Blocked(ITeleportWorld w, int x, int y, int z, int endX, int endY, int endZ, int endTop)
        {
            int top = z + 1;
            bool atEnd = x == endX && y == endY;
            ushort land = w.LandId(x, y);
            AverageZ(w, x, y, out int landLow, out _, out int landTop);

            if (landLow <= top && landTop >= z && !(atEnd && landLow <= endTop && landTop >= endZ) && !IsIgnoredLand(land))
                return true;

            IReadOnlyList<TeleportPiece> pieces = w.Pieces(x, y);
            bool anything = false;

            for (int i = 0; i < pieces.Count; i++)
            {
                TeleportPiece p = pieces[i];
                if (p.Kind == TeleportPieceKind.Mobile)
                    continue;
                anything = true;
                if (!p.StopsSight)
                    continue;

                int pieceTop = p.Z + p.CalcHeight;
                // RunUO takes a piece one above the line too; this shard doesn't (a line passing just
                // under a roof, a stair or a block of stone is clear: 17 of 17, teleport_check).
                if (p.Z <= z && pieceTop >= z && !(atEnd && p.Z <= endTop && pieceTop >= endZ))
                    return true;
            }

            return land == INVALID_LAND && !anything;
        }
    }
}
