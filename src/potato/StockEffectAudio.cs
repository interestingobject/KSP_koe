using System;
using System.Collections.Generic;

namespace Koe.Potato
{
    internal static class StockEffectAudio
    {
        // Preload flags in the verified stock sharedassets9 scene.
        internal static readonly Dictionary<string, int> PreloadFlag =
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "EXPLOSION Long Bright Debris Tail (stereo)", 79001652 },
                { "ExplosionRockDebr EXP026801", 79001764 },
                { "EXPLOSION Long Bright with Smooth Tail (stereo)", 79002000 },
                { "ExplosionRockDebr EXP026902", 79002116 },
                { "ExplosionNoDebris EXP020101", 79002228 },
                { "EXPLOSION Long Two Stage Burning then Smooth Short Tail (stereo)", 79002592 },
                { "AMBIENCE SCI-FI Large Space Hangar Deep Smooth (loop stereo)", 79002852 },
                { "EXPLOSION Long with Smooth Tail (stereo)", 79002976 },
                { "EXPLOSION Long Distant Impact Rumble (stereo)", 79003112 },
                { "ExplosionRockDebr EXP027101", 79003228 },
                { "ExplosionNoDebris EXP022401", 79003444 },
                { "EXPLOSION Long Bright with Burning Tail (stereo)", 79003576 },
                { "ExplosionWoodDebr EXP026201", 79003692 },
                { "EXPLOSION Long Impact with Long Tail (stereo)", 79003824 },
                { "EXPLOSION Long Distant with Tail (stereo)", 79003956 },
                { "EXPLOSION Medium Double Glass Debris (stereo)", 79004088 },
                { "NUCLEAR Burning Air Long Echo Tail (stereo)", 79004220 },
                { "EXPLOSION Long Fiery with Tail (stereo)", 79004344 },
                { "ExplosionMetalDeb EXP025601", 79004460 },
                { "ExplosionMetalDeb EXP025101", 79004572 },
                { "ExplosionNoDebris EXP020302", 79004684 },
                { "ExplosionMetalDeb EXP025502", 79004796 },
                { "ExplosionNoDebris EXP022301", 79004908 },
                { "ExplosionNoDebris EXP022601", 79005020 },
                { "ExplosionMetalDeb EXP025401", 79005236 },
                { "EXPLOSION Long Bright with Fiery Raising Tail (stereo)", 79005376 },
                { "UnderwaterExploV1 CM046301", 79005492 },
                { "ExplosionRockDebr EXP027002", 79005604 },
                { "ExplosionNoDebris EXP021801", 79005820 },
                { "ExplosionWoodDebr EXP026302", 79005932 },
                { "ExplosionNoDebris EXP021201", 79006164 },
                { "EXPLOSION Medium Quick with Burning Tail (stereo)", 79006300 },
                { "EXPLOSION Long Rumbling Tail (stereo)", 79006528 },
                { "DEMOLISH Wood & Metal Deep (stereo)", 79006756 },
                { "UnderwaterExploV2 CM046401", 79007076 },
                { "EXPLOSION Long Weak Pure Noise (stereo)", 79007200 },
                { "ExplosionRockDebr EXP027201", 79007316 },
                { "EXPLOSION Long Impact Explosion (stereo)", 79007440 },
                { "ExplosionGlassDeb EXP024801", 79007556 },
                { "ExplosionNoDebris EXP021901", 79007668 },
                { "EXPLOSION Long Dirty with Burning Tail (stereo)", 79007800 },
                { "ExplosionGlassDeb EXP024701", 79007916 },
                { "ExplosionNoDebris EXP021101", 79008028 },
                { "ExplosionRockDebr EXP027001", 79008140 },
            };
    }
}
