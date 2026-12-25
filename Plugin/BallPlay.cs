using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using Math = System.Math;

namespace CrapMechanics
{
    /// <summary>0.43.0 (Andre: "the ball is pushing the player, it has to be the other way round ... press E and hold the ball like the mission
    /// objects ... while holding, a left click throws it, not hard and in an arc upwards").
    ///
    /// The game's player is a capsule moved by hand (PlayerControllersFixedUpdate: radius 0.34, 0.56 up and down from its centre, WEIGHT 100): it
    /// is pushed OUT of whatever overlaps it and never pushes anything — so a loose ball shoved the player and the player could not move it.
    /// Here, every physics tick on the machine that runs the physics:
    ///  - PUSH: a ball that touches a standing player (or is about to: 5 cm) takes the speed they close in with (the player's = how they
    ///    really moved, or what their legs ask for, whichever is more towards the ball), plus a bit of its bounce, by
    ///    the weights of the two (player 100 kg): walking into a light ball rolls it ahead, a light ball that rolls into the player bounces
    ///    off, a 200 kg one still shoves. The player is never written to.
    ///  - HOLD: aiming at a loose ball within reach, the game's action key picks it up — it is pulled to a point in front of the camera
    ///    (its speed set every tick: no joint, no collider change), the same key lets it go, the left mouse button throws it along the aim
    ///    lifted into an arc. Only the local player of the machine that runs the physics (host / solo): a client's key does nothing.</summary>
    internal static partial class JointSystem
    {
        public static bool BallPush = true, BallHold = true; public static float BallHoldMaxKg = 60f, BallThrowSpeed = 6f, BallReach = 2.8f;
        const float PlayerR = 0.34f, PlayerHalf = 0.56f, PlayerKg = 100f;
        struct PlayerNow { public long k; public float3 pos, up, v, walk; }
        static readonly List<PlayerNow> playersNow = new List<PlayerNow>();
        static readonly Dictionary<long, float3> playerPrev = new Dictionary<long, float3>();
        static EntityQuery qPlayers; static TypeIndex tiPcdB, tiAttB; static bool bpOk, bpFailed;
        static float tHoldOut; static Ball held, aimedBall; static bool throwAsk, actWas, viewOk; static float3 viewEye, viewFwd, viewUp; static Entity viewPlayer; static float heldFar;

        static void ForgetBallPlay() { held = null; aimedBall = null; throwAsk = false; viewOk = false; playerPrev.Clear(); playersNow.Clear(); heldOffPart = Entity.Null; heldOffBlob = IntPtr.Zero; }

        // ---------------------------------------------------------------- the ball in the hand does not collide with the players
        /// <summary>0.43.0 (Andre: "take the collision off only between me and the ball while I hold it"): the game keeps what a player holds
        /// in its own collision layer (HeldDynamicObject, bit 13), which the player's capsule does not look at (its filter is 0x2941B) and
        /// everything else does. The held ball's collider goes to that layer — in the part's own collider (root and children; filter at +8:
        /// SealWatch.PartOf's layout), checked every tick because the game may rebuild it — and comes back when the ball is let go.</summary>
        const uint HeldLayer = 1u << 13;
        static TypeIndex tiPcB; static bool pcBOk, pcBFailed, heldOffSaid; static Entity heldOffPart; static IntPtr heldOffBlob; static uint heldRootWas, heldLeafWas;
        static unsafe bool PartBlob(EntityManager em, Entity part, out byte* c)
        {
            c = null;
            if (!pcBOk) { if (pcBFailed) return false; try { tiPcB = TypeManager.GetTypeIndex(Il2CppType.Of<PhysicsCollider>()); pcBOk = true; } catch (Exception ex) { pcBFailed = true; ModLog.Warn("ball in the hand: no PhysicsCollider type (" + ex.Message + ") — it keeps colliding with the player"); return false; } }
            if (!Ecs.Alive(em, part) || !Ecs.HasC(em, part, tiPcB)) return false;
            c = (byte*)*(IntPtr*)Ecs.RO(em, part, tiPcB); return c != null;
        }
        static unsafe void HeldLayerOn(EntityManager em, Entity part)
        {
            if (!PartBlob(em, part, out var c)) return;
            if (heldOffPart.Index != part.Index || heldOffPart.Version != part.Version || heldOffBlob != (IntPtr)c)
            {
                HeldLayerOff(em);
                heldOffPart = part; heldOffBlob = (IntPtr)c; heldRootWas = *(uint*)(c + 8); heldLeafWas = heldRootWas;
            }
            int n = 0;
            if (c[0] == 8)
            {
                int off = *(int*)(c + 24); n = *(int*)(c + 28); if (n <= 0 || n > 64 || off <= 0) return;   // (a ball alone in its part: one child)
                byte* kids = c + 24 + off;
                for (int i = 0; i < n; i++) { byte* ch = kids + 40 * i; byte* col = ch + 28 + *(int*)(ch + 28); if (*(uint*)(col + 8) != HeldLayer) { if (i == 0) heldLeafWas = *(uint*)(col + 8); *(uint*)(col + 8) = HeldLayer; } }
            }
            if (*(uint*)(c + 8) != HeldLayer) { heldRootWas = *(uint*)(c + 8); *(uint*)(c + 8) = HeldLayer; }
            if (!heldOffSaid) { heldOffSaid = true; ModLog.Info("ball in the hand: its collider (type " + c[0] + ", " + n + " child(ren), layer 0x" + heldRootWas.ToString("X") + " / 0x" + heldLeafWas.ToString("X") + ") moved to the game's held-object layer 0x2000 — the players do not collide with it"); }
        }
        static unsafe void HeldLayerOff(EntityManager em)
        {
            if (Ecs.IsNull(heldOffPart)) return;
            var part = heldOffPart; var blob = heldOffBlob; heldOffPart = Entity.Null; heldOffBlob = IntPtr.Zero;
            if (!PartBlob(em, part, out var c) || (IntPtr)c != blob) return;   // the game rebuilt the collider: it has its own layers again
            if (c[0] == 8)
            {
                int off = *(int*)(c + 24), n = *(int*)(c + 28); if (n <= 0 || n > 64 || off <= 0) return;
                byte* kids = c + 24 + off;
                for (int i = 0; i < n; i++) { byte* ch = kids + 40 * i; byte* col = ch + 28 + *(int*)(ch + 28); if (*(uint*)(col + 8) == HeldLayer) *(uint*)(col + 8) = heldLeafWas; }
            }
            if (*(uint*)(c + 8) == HeldLayer) *(uint*)(c + 8) = heldRootWas;
        }

        // ---------------------------------------------------------------- every frame: the keys
        static void BallPlayFrame(EntityManager em)
        {
            aimedBall = null; viewOk = false;
            bool act = InputKeys.Holding(Phone.ActionKey), actDown = act && !actWas; actWas = act;
            if (!BallHold || !Signal.Launched || balls.Count == 0) { held = null; throwAsk = false; return; }
            bool client = !Multi.Authoritative(em);   // 0.43.0: a client picks up and throws too — the host moves the ball (GameNet.cs)
            if (held != null && (!Ecs.Alive(em, held.block) || held.alone == 0)) held = null;
            bool free = Wrench.View(em, out viewEye, out viewFwd, out viewUp, out viewPlayer) && !Wrench.AnyOverlay(em) && !Hotbar.SeatedNow(em) && !Phone.Dead(em) && !FreeCursor;
            if (!free) { if (held != null) { ModLog.Info("ball " + held.block.Index + ": let go (seated, a menu, or no view)"); held = null; } throwAsk = false; return; }
            viewOk = true;
            if (held != null)
            {
                bool click = false; try { var m = Mouse.current; click = m != null && m.leftButton.wasPressedThisFrame; } catch (Exception) { }
                if (client)
                {
                    string hg = BallGuid(em, held);
                    var want = Ecs.Sub(Ecs.Sub(Ecs.Add(viewEye, Ecs.Mul(viewFwd, held.r + 0.8f)), Ecs.Mul(viewUp, 0.18f + 0.35f * held.r)), Ecs.Position(em, held.block));
                    if (actDown) { ModNet.SendHold(hg, new float3(), 0); held = null; return; }
                    if (click)
                    {
                        ModNet.SendHold(hg, Ecs.Mul(Ecs.Norm(Ecs.Add(viewFwd, Ecs.Mul(viewUp, 0.45f))), BallThrowSpeed), 2); held = null; return;
                    }
                    if (Ecs.Len(want) > 2.5f) { heldFar += Time.unscaledDeltaTime; if (heldFar > 0.7f) { ModNet.SendHold(hg, new float3(), 0); held = null; return; } } else heldFar = 0f;
                    tHoldOut += Time.unscaledDeltaTime; if (tHoldOut >= 0.05f) { tHoldOut = 0f; ModNet.SendHold(hg, want, 1); }
                    return;
                }
                if (actDown) { ModLog.Info("ball " + held.block.Index + ": let go"); held = null; throwAsk = false; return; }
                if (click) throwAsk = true;
                return;
            }
            if (Hotbar.HoldingNow(em)) return;   // a package, a lever being dragged...
            float best = BallReach;
            foreach (var b in balls.Values)
            {
                if (b.alone == 0 || !Ecs.Alive(em, b.block)) continue;
                var d = Ecs.Sub(Ecs.Position(em, b.block), viewEye); float t = Ecs.Dot(d, viewFwd); if (t <= 0f) continue;
                float ra = Math.Max(b.r, 0.09f), perp2 = Ecs.Dot(d, d) - t * t, r2 = ra * ra; if (perp2 > r2) continue;   // (the 12.5 cm ball is aimed at as if it were 18)
                float hit = t - (float)Math.Sqrt(r2 - perp2);
                if (hit < best) { best = hit; aimedBall = b; }
            }
            if (aimedBall != null && actDown)
            {
                if (aimedBall.mass > BallHoldMaxKg) ShipShare.Toast(LocText("SC_Ball_TooHeavy", "This ball is too heavy to pick up ({0} kg; up to {1} kg)").Replace("{0}", aimedBall.mass.ToString("0")).Replace("{1}", BallHoldMaxKg.ToString("0")));
                else { held = aimedBall; heldFar = 0f; throwAsk = false; tHoldOut = 9f; ModLog.Info("ball " + held.block.Index + ": picked up (" + held.mass.ToString("0.0") + " kg)" + (client ? " — the host moves it" : "")); }
            }
        }

        // ---------------------------------------------------------------- every physics tick (end of GravTick)
        static unsafe void BallPlayTick(EntityManager em, float dt)
        {
            if (!Ecs.IsNull(heldOffPart) && (held == null || !Ecs.Alive(em, held.block) || Ecs.K(Ecs.Parent(em, held.block)) != Ecs.K(heldOffPart))) { try { HeldLayerOff(em); } catch (Exception ex) { heldOffPart = Entity.Null; WarnLimited("ball in the hand (collision back): " + ex.Message); } }
            if (ballOfPart.Count == 0 || (!BallPush && held == null && remoteHolds.Count == 0)) { if (playerPrev.Count > 0) playerPrev.Clear(); return; }
            if (!bpOk)
            {
                if (bpFailed) return;
                try
                {
                    tiPcdB = TypeManager.GetTypeIndex(Il2CppType.Of<PlayerControllerData>()); tiAttB = TypeManager.GetTypeIndex(Il2CppType.Of<DynamicObjectAttachedTo>());
                    var a = new Il2CppStructArray<ComponentType>(2); a[0] = ComponentType.ReadOnly(tiPcdB); a[1] = ComponentType.ReadOnly(Ecs.tiLT);
                    qPlayers = em.CreateEntityQuery(a); bpOk = true;
                }
                catch (Exception ex) { bpFailed = true; ModLog.Warn("balls and players: " + ex.Message); return; }
            }
            // the players that stand somewhere: centre, up, and how they really moved since the last tick
            playersNow.Clear();
            foreach (var pe in Ecs.QueryList(qPlayers))
            {
                if (!Ecs.HasC(em, pe, Ecs.tiLT) || !Ecs.HasC(em, pe, tiPcdB)) continue;
                if (!(*(float*)((byte*)Ecs.RO(em, pe, tiPcdB) + 512) > 0f)) continue;                                   // PlayerControllerData._health01
                if (Ecs.HasC(em, pe, tiAttB) && !Ecs.IsNull(*(Entity*)Ecs.RO(em, pe, tiAttB))) { playerPrev.Remove(Ecs.K(pe)); continue; }   // seated
                var lt = (LocalTransform*)Ecs.RO(em, pe, Ecs.tiLT); long k = Ecs.K(pe);
                var v = new float3(); if (playerPrev.TryGetValue(k, out var was)) { v = Ecs.Mul(Ecs.Sub(lt->Position, was), 1f / dt); if (Ecs.Len(v) > 30f) v = new float3(); }
                playerPrev[k] = lt->Position;
                // what the legs ask for (PlayerControllerData._movementAxes +192, _movingSpeed +352: the game moves the capsule by this, by hand,
                // and stops it AT whatever is in the way — so against a ball the real speed is 0 and only this says the player is walking into it)
                var pc = (byte*)Ecs.RO(em, pe, tiPcdB); float ax = *(float*)(pc + 192), az = *(float*)(pc + 196), sp = *(float*)(pc + 352);
                var walk = (float.IsNaN(ax) || float.IsNaN(az) || float.IsNaN(sp) || Math.Abs(sp) > 40f) ? new float3() : Ecs.Mul(Ecs.Rot(lt->Rotation, new float3 { x = ax, z = az }), sp);
                playersNow.Add(new PlayerNow { k = k, pos = lt->Position, up = Ecs.Rot(lt->Rotation, Ecs.UY), v = v, walk = walk });
            }
            if (playerPrev.Count > 64) playerPrev.Clear();
            foreach (var kv in ballOfPart)
            {
                var b = kv.Value; var part = Ecs.Parent(em, b.block);
                if (!Ecs.IsPart(em, part) || !Ecs.HasC(em, part, Ecs.tiVel) || !Ecs.HasC(em, part, Ecs.tiMass) || !Ecs.HasC(em, part, Ecs.tiLT)) continue;
                var pm = (PhysicsMass*)Ecs.RO(em, part, Ecs.tiMass); var plt = (LocalTransform*)Ecs.RO(em, part, Ecs.tiLT);
                var c = Ecs.Add(plt->Position, Ecs.Rot(plt->Rotation, pm->Transform.pos));
                if (b == held) { try { HoldTick(em, b, part, c, dt); } catch (Exception ex) { WarnLimited("ball in the hand: " + ex.Message); held = null; } continue; }
                if (remoteHolds.Count > 0) { try { if (RemoteHoldTick(em, b, part)) continue; } catch (Exception ex) { WarnLimited("ball in a client's hand: " + ex.Message); remoteHolds.Clear(); } }
                if (!BallPush) continue;
                foreach (var p in playersNow)
                {
                    // (for a ball smaller than the capsule's round end the player counts as a cylinder down to the feet: the round end would
                    // press a small ball into the floor instead of rolling it away)
                    float t = Math.Max(-(PlayerHalf + PlayerR - Math.Min(b.r, PlayerR)), Math.Min(PlayerHalf, Ecs.Dot(Ecs.Sub(c, p.pos), p.up)));
                    var d = Ecs.Sub(c, Ecs.Add(p.pos, Ecs.Mul(p.up, t))); float dist = Ecs.Len(d);
                    float gap = dist - (b.r + PlayerR); if (gap > 0.05f || dist < 1e-4f) continue;
                    var n = Ecs.Mul(d, 1f / dist); float share = PlayerKg / (PlayerKg + b.mass);
                    var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
                    float vn = Ecs.Dot(pv->Linear, n) - Math.Max(Ecs.Dot(p.v, n), Ecs.Dot(p.walk, n)), add = 0f;
                    if (vn < 0f) add = -(1f + 0.5f * b.bounce) * vn * share;                 // closing in: the ball takes it (and a bit of its bounce)
                    if (gap < 0f) add = Math.Max(add, Math.Min(-gap * 20f, 4f) * share);      // inside the player: out
                    if (add > 0f) pv->Linear = Ecs.Add(pv->Linear, Ecs.Mul(n, add));
                }
            }
        }

        /// <summary>The ball in the hand: its speed is the player's plus what takes it to the point in front of the camera; a throw is the aim
        /// lifted into an arc, weaker for a heavy ball.</summary>
        static unsafe void HoldTick(EntityManager em, Ball b, Entity part, float3 c, float dt)
        {
            if (!viewOk) return;
            var pv = (PhysicsVelocity*)em.GetComponentDataRawRW(part, Ecs.tiVel);
            var pvel = new float3(); var up = viewUp; long kp = Ecs.K(viewPlayer);
            foreach (var p in playersNow) if (p.k == kp) { pvel = p.v; up = p.up; break; }
            if (throwAsk)
            {
                throwAsk = false; held = null;
                float sp = BallThrowSpeed * Math.Min(1f, (float)Math.Sqrt(10f / Math.Max(0.1f, b.mass)));
                pv->Linear = Ecs.Add(pvel, Ecs.Mul(Ecs.Norm(Ecs.Add(viewFwd, Ecs.Mul(up, 0.45f))), sp));
                ModLog.Info("ball " + b.block.Index + ": thrown at " + sp.ToString("0.0") + " m/s");
                return;
            }
            HeldLayerOn(em, part);
            var target = Ecs.Sub(Ecs.Add(viewEye, Ecs.Mul(viewFwd, b.r + 0.8f)), Ecs.Mul(viewUp, 0.18f + 0.35f * b.r));
            var err = Ecs.Sub(target, c); float e = Ecs.Len(err);
            if (e > 1.6f) { heldFar += dt; if (heldFar > 0.4f) { ModLog.Info("ball " + b.block.Index + ": let go (it got stuck " + e.ToString("0.0") + " m away)"); held = null; return; } } else heldFar = 0f;
            var pull = Ecs.Mul(err, 14f); float pl = Ecs.Len(pull); if (pl > 12f) pull = Ecs.Mul(pull, 12f / pl);
            pv->Linear = Ecs.Add(pvel, pull); pv->Angular = Ecs.Mul(pv->Angular, 0.8f);
        }

        // ---------------------------------------------------------------- the hint under the crosshair
        static GUIStyle sBall, sBallShadow; static float sBallFs = -1f;
        internal static void BallGui()
        {
            ToolsGui();
            bool ball = viewOk && (held != null || aimedBall != null);
            if (!ball && chessHint == null) return;
            string key = Phone.ActionKey.ToString();
            string s = !ball ? chessHint : held != null ? LocText("SC_Ball_HintHeld", "[{0}] let go     left click: throw").Replace("{0}", key)
                     : aimedBall.mass > BallHoldMaxKg ? LocText("SC_Ball_HintHeavy", "too heavy to pick up") : LocText("SC_Ball_HintPick", "[{0}] pick up").Replace("{0}", key);
            float fs = Math.Max(12f, Screen.height / 60f);
            if (sBall == null || Math.Abs(fs - sBallFs) > 0.5f)
            {
                sBallFs = fs; sBall = Wrench.TextStyle(fs, new Color(1f, 1f, 1f, 0.95f), TextAnchor.MiddleCenter, false); sBallShadow = Wrench.TextStyle(fs, new Color(0f, 0f, 0f, 0.8f), TextAnchor.MiddleCenter, false);
            }
            var r = new Rect(Screen.width * 0.5f - 500f, Screen.height * 0.5f + fs * 3.2f, 1000f, fs * 1.6f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), s, sBallShadow); GUI.Label(r, s, sBall);
        }
    }
}
