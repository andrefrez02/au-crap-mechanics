using System;
using Unity.Entities;

namespace CrapMechanics
{
    /// <summary>0.42.3 — [Physics] max_ticks_per_frame (Andre's big ship at 10 fps: each frame ran 6 physics ticks to keep up with the clock,
    /// which is what made it that slow). The game's fixed step catches up with real time through the world's MaximumDeltaTime (how much time
    /// one frame may hand to the simulation). Lowering it to N ticks' worth caps the catch-up: the frames get shorter and, while the cap is
    /// hit, the game runs slower than the clock (everything of the game uses the same clamped time, so it is a consistent slow motion).
    /// Alone / host with nobody else only; the game's own value goes back when it is turned off or others join.</summary>
    internal static class TickCap
    {
        public static int Max;
        static float orig = -1f; static bool applied, failed; static int logged = -1;
        public static void Step(World w, EntityManager em)
        {
            if (failed || w == null || !w.IsCreated) return;
            try
            {
                bool want = Max > 0 && !Multi.Networked(em);
                if (want)
                {
                    if (!applied) orig = w.MaximumDeltaTime;
                    float v = Math.Max(1, Max) / 60f + 0.0005f;
                    if (Math.Abs(w.MaximumDeltaTime - v) > 1e-5f) w.MaximumDeltaTime = v;
                    applied = true;
                    if (logged != Max) { logged = Max; ModLog.Info("physics: at most " + Max + " tick(s) per frame (the game's own limit was " + (orig * 60f).ToString("F0") + "); the game runs slower than the clock while a frame would need more"); }
                }
                else if (applied) { w.MaximumDeltaTime = orig; applied = false; logged = -1; ModLog.Info("physics: the game's own limit of ticks per frame is back"); }
            }
            catch (Exception ex) { failed = true; ModLog.Warn("physics: max_ticks_per_frame could not be applied (" + ex.Message + ")"); }
        }
        public static void Forget() { applied = false; logged = -1; }
    }
}
