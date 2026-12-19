using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Unity.Entities;

namespace CrapMechanics
{
    /// <summary>0.38.13: the Bearing's torsion coil (extra renderer at (0, models_v2.BEARING_COIL_Y, 0)) is drawn only while its SPRING knob is on.
    /// Hidden the way the game hides a block (CRPLayerID 31); shown with the layer of the block's other renderers.</summary>
    internal static class BearingCoil
    {
        const float CoilY = -0.045f, ArmCoilY = -0.09f, Arm3CoilY = -0.063f; const int Hidden = 31;   // 0.38.19: + the Arm Bearing's (models_v2.ARM_COIL_Y)
        static TypeIndex tiLayer; static bool ok, failed;
        static readonly Dictionary<long, Entity> coils = new Dictionary<long, Entity>();
        public static unsafe void Show(EntityManager em, Entity block, bool on)
        {
            if (!ok) { if (failed) return; try { tiLayer = TypeManager.GetTypeIndex(Il2CppType.Of<CRPLayerID>()); ok = true; } catch (Exception ex) { failed = true; ModLog.Warn("bearing coil: " + ex.Message); return; } }
            try
            {
                long kb = Ecs.K(block);
                if (!coils.TryGetValue(kb, out var coil) || !Ecs.Alive(em, coil))
                {
                    coil = Entity.Null;
                    foreach (var f in Ecs.Children(em, block))
                    {
                        if (!Ecs.HasC(em, f, Ecs.tiLT) || !Ecs.HasC(em, f, tiLayer)) continue;
                        var p = Ecs.LT(em, f).Position;
                        if (Math.Abs(p.x) < 1e-3f && Math.Abs(p.z) < 1e-3f && (Math.Abs(p.y - CoilY) < 1e-3f || Math.Abs(p.y - ArmCoilY) < 1e-3f || Math.Abs(p.y - Arm3CoilY) < 1e-3f || Math.Abs(p.y - 0.017f) < 1e-3f)) { coil = f; break; }
                    }
                    if (coils.Count > 4000) coils.Clear();
                    coils[kb] = coil;
                }
                if (Ecs.IsNull(coil)) return;
                int cur = *(int*)Ecs.RO(em, coil, tiLayer);
                // 0.38.14 (Andre: "with G the model's spring stays where it was"): the game hides a block moved with G the same way; then the coil
                // hides with it. Shown = the layer of the block's other renderers, hidden when they all are.
                int layer = Hidden;
                foreach (var f in Ecs.Children(em, block))
                {
                    if (f.Index == coil.Index || !Ecs.HasC(em, f, tiLayer)) continue;
                    int l = *(int*)Ecs.RO(em, f, tiLayer); if (l != Hidden) { layer = l; break; }
                }
                int want = on ? layer : Hidden;
                if (cur != want) *(int*)em.GetComponentDataRawRW(coil, tiLayer) = want;
            }
            catch (Exception) { }
        }
    }
}
