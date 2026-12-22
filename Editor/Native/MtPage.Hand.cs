using System;
using System.Collections.Generic;
using System.Linq;

namespace MotionTool.Native
{
    /// <summary>手のパッドの指の関節（handRig の 1 つ）</summary>
    public sealed class HandJoint { public int i; public string kind; public V3 hP, axisP, dP, mP, sP; }

    /// <summary>手のパッド（指を、手の絵のドラッグで曲げる・開く）。絵を描くのはウィンドウ</summary>
    public partial class MtPage
    {
        public static readonly string[] FINGERS = { "Thumb", "Index", "Middle", "Ring", "Little" };
        public static readonly string[] JOINTS = { "Proximal", "Intermediate", "Distal" };
        public static readonly Dictionary<string, string> FINGER_JA = new Dictionary<string, string> { ["Thumb"] = "親指", ["Index"] = "人差し指", ["Middle"] = "中指", ["Ring"] = "薬指", ["Little"] = "小指" };
        public static readonly Dictionary<string, string> JOINT_JA = new Dictionary<string, string> { ["Proximal"] = "付け根", ["Intermediate"] = "第2関節", ["Distal"] = "第1関節" };
        /// <summary>絵の指（左手の甲、親指が右）: 付け根・指先・太さ</summary>
        public static readonly Dictionary<string, (double[] b, double[] t, double w)> HAND_DRAW = new Dictionary<string, (double[], double[], double)>
        {
            ["Little"] = (new double[] { 50, 114 }, new double[] { 34, 60 }, 15),
            ["Ring"] = (new double[] { 76, 102 }, new double[] { 70, 38 }, 17),
            ["Middle"] = (new double[] { 102, 98 }, new double[] { 104, 26 }, 18),
            ["Index"] = (new double[] { 128, 102 }, new double[] { 138, 38 }, 17),
            ["Thumb"] = (new double[] { 146, 162 }, new double[] { 184, 114 }, 18),
        };
        public static readonly Dictionary<string, double> JOINT_T = new Dictionary<string, double> { ["Proximal"] = 0.04, ["Intermediate"] = 0.42, ["Distal"] = 0.72 };
        public static readonly Dictionary<string, double> THUMB_T = new Dictionary<string, double> { ["Proximal"] = 0.02, ["Intermediate"] = 0.44, ["Distal"] = 0.74 };
        static readonly Dictionary<string, double[]> RANGE_BEND = new Dictionary<string, double[]> { ["Proximal"] = new double[] { -85, 100 }, ["Intermediate"] = new double[] { -30, 120 }, ["Distal"] = new double[] { -50, 100 } };
        static readonly Dictionary<string, double[]> RANGE_THUMB = new Dictionary<string, double[]> { ["Proximal"] = new double[] { -60, 70 }, ["Intermediate"] = new double[] { -60, 90 }, ["Distal"] = new double[] { -80, 100 } };
        static readonly Dictionary<string, double[]> RANGE_SPREAD = new Dictionary<string, double[]> { ["Thumb"] = new double[] { -45, 85 }, ["Index"] = new double[] { -40, 45 }, ["Middle"] = new double[] { -40, 40 }, ["Ring"] = new double[] { -45, 35 }, ["Little"] = new double[] { -60, 35 } };

        /// <summary>S.handPad（ページは localStorage の mt.handPad、ウィンドウが覚える）</summary>
        public bool handPad = true;

        public sealed class HandDrag
        {
            public string zone; public double x, y; public double[] dir; public bool moved, spread, whole;
            public List<(string f, string g, HandJoint J, double bend, double spr)> list;
        }
        public sealed class HPState { public string side, shown = ""; public HandDrag drag; public string info = ""; }
        public readonly HPState HP = new HPState();

        Dictionary<string, Dictionary<string, Dictionary<string, HandJoint>>> handRigs;

        /// <summary>指の骨ごとの、曲げる・開く向き（親の骨の元のポーズでの向き）</summary>
        public Dictionary<string, Dictionary<string, HandJoint>> handRig(string side)
        {
            if (handRigs == null || handRigsOf != M) { handRigs = new Dictionary<string, Dictionary<string, Dictionary<string, HandJoint>>>(); handRigsOf = M; }
            if (handRigs.TryGetValue(side, out var have)) return have;
            int? hand = M.H(side + "Hand"), ip = M.H(side + "IndexProximal"), lp = M.H(side + "LittleProximal") ?? M.H(side + "RingProximal");
            Dictionary<string, Dictionary<string, HandJoint>> rig = null;
            if (hand != null && ip != null && lp != null)
            {
                var P = M.restWP;
                V3 dirOf(int i)
                {
                    int c = M.children[i].FindIndex(k => P[k].DistanceToSquared(P[i]) > 1e-10);
                    return (c >= 0 ? P[M.children[i][c]].Clone().Sub(P[i]) : P[i].Clone().Sub(P[M.parent[i]])).Normalize();
                }
                var toThumb = P[ip.Value].Clone().Sub(P[lp.Value]).Normalize();
                var palm = P[ip.Value].Clone().Sub(P[hand.Value]).Cross(P[lp.Value].Clone().Sub(P[hand.Value])).Normalize();
                if (palm.y > 0) palm.Negate();
                rig = new Dictionary<string, Dictionary<string, HandJoint>>();
                foreach (var f in FINGERS)
                {
                    rig[f] = new Dictionary<string, HandJoint>();
                    var target = f == "Thumb" ? palm.Clone().Sub(toThumb).Normalize() : palm;
                    foreach (var g in JOINTS)
                    {
                        int? ii = M.H(side + f + g);
                        if (ii == null) continue;
                        int i = ii.Value;
                        var d = dirOf(i);
                        Dof dw = null; M.dofWorld?.TryGetValue(i, out dw);
                        if (dw?.kind == "hinge" && g != "Proximal")
                        {
                            var h = dw.hinge.Clone();
                            if (h.Clone().Cross(d).Dot(target) < 0) h.Negate();
                            rig[f][g] = new HandJoint { i = i, kind = "hinge", hP = toParentFrame(i, h), axisP = M.dof[i].axis };
                            continue;
                        }
                        // 付け根: 曲げの軸は第 2 関節のヒンジにそろえる（無ければ、指の付け根を結ぶ線か手のひらの法線）
                        Dof next = null; int? ni = M.H(side + f + "Intermediate");
                        if (ni != null) M.dofWorld?.TryGetValue(ni.Value, out next);
                        var hint = next?.kind == "hinge" ? next.hinge : f == "Thumb" ? palm : toThumb;
                        var m = hint.Clone().Cross(d);
                        if (m.LengthSq() < 1e-8) continue;
                        m.Normalize();
                        if (m.Dot(target) < 0) m.Negate();
                        var s = d.Clone().Cross(m);
                        if (s.Dot(toThumb) < 0) s.Negate();
                        rig[f][g] = new HandJoint { i = i, kind = "swing", dP = toParentFrame(i, d), mP = toParentFrame(i, m), sP = toParentFrame(i, s) };
                    }
                }
            }
            handRigs[side] = rig;
            return rig;
        }
        Model handRigsOf;

        /// <summary>関節の今の曲げと開き（ラジアン）</summary>
        public (double bend, double spread) jointAngles(HandJoint J)
        {
            var delta = M.bones[J.i].quaternion.Clone().Multiply(M.restQ[J.i].Clone().Invert());
            if (J.kind == "hinge") return (hingeAngle(delta, J.axisP, J.hP), 0);
            var v = J.dP.Clone().ApplyQuaternion(delta);
            double x = v.Dot(J.dP), y = clamp(v.Dot(J.mP), -1, 1), z = v.Dot(J.sP);
            if (x >= 0) return (Math.Asin(y), Math.Atan2(z, x));
            return (Math.Sign(y == 0 ? 1 : y) * (Math.PI - Math.Asin(Math.Abs(y))), Math.Atan2(-z, -x));
        }

        /// <summary>関節を曲げと開きの角度にする。付け根は自由度の軸まわりにねじらない</summary>
        public void setJointAngles(HandJoint J, double bend, double spread)
        {
            var b = M.bones[J.i];
            Q q;
            if (J.kind == "hinge") q = axisAngleQ(J.hP, bend);
            else
            {
                var v = J.dP.Clone().MultiplyScalar(Math.Cos(bend) * Math.Cos(spread))
                    .AddScaledVector(J.sP, Math.Cos(bend) * Math.Sin(spread)).AddScaledVector(J.mP, Math.Sin(bend)).Normalize();
                q = new Q().SetFromUnitVectors(J.dP, v);
                Dof dof = null; M.dof?.TryGetValue(J.i, out dof);
                if (dof?.kind == "swing")
                {
                    for (int k = 0; k < 8; k++)
                    {
                        q = swingTwist(q, dof.axis).swing;
                        q.Premultiply(new Q().SetFromUnitVectors(J.dP.Clone().ApplyQuaternion(q), v));
                    }
                    q = swingTwist(q, dof.axis).swing;
                }
            }
            b.quaternion.Copy(q.Multiply(M.restQ[J.i])).Normalize();
            b.UpdateMatrixWorld(true);
        }

        /// <summary>選んでいる物が手首か指（か手先の IK）なら、その側</summary>
        public string handSideOfSel()
        {
            if (M == null || S.sel == null) return null;
            if (S.sel.kind == "ik") { var k = S.sel.limb >= 0 && S.sel.limb < M.limbs.Count ? M.limbs[S.sel.limb].key : null; return k == "LeftHand" ? "Left" : k == "RightHand" ? "Right" : null; }
            if (S.sel.kind != "bone") return null;
            foreach (var kv in M.human)
            {
                if (kv.Value != S.sel.i) continue;
                var m = System.Text.RegularExpressions.Regex.Match(kv.Key, "^(Left|Right)(Hand|Thumb|Index|Middle|Ring|Little)");
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        /// <summary>パッドを出す側（syncHandPad）。出さないときは null</summary>
        public string syncHandPad()
        {
            string side = HP.drag == null && handPad && M != null && !S.playing ? handSideOfSel() : HP.drag != null ? HP.side : null;
            var rig = side != null ? handRig(side) : null;
            string key = rig != null ? side : "";
            if (key == HP.shown) return key == "" ? null : HP.side;
            HP.shown = key;
            if (key == "") return null;
            HP.side = side;
            HP.info = "";
            return side;
        }
        public bool handZoneOk(string zone)
        {
            var rig = HP.side != null ? handRig(HP.side) : null;
            if (rig == null) return false;
            if (zone == "palm") return true;
            var p = zone.Split(':');
            return rig.TryGetValue(p[0], out var r) && r.ContainsKey(p[1] == "spread" ? "Proximal" : p[1]);
        }

        /// <summary>ドラッグで動かす関節。sym のときは反対の手の同じ関節も</summary>
        HandDrag handTargets(string zone, bool shift)
        {
            string f = null, g = "all";
            if (zone != "palm") { var p = zone.Split(':'); f = p[0]; g = p[1]; }
            bool spread = g == "spread";
            List<(string, string, HandJoint)> pick(Dictionary<string, Dictionary<string, HandJoint>> rig)
            {
                var o = new List<(string, string, HandJoint)>();
                if (rig == null) return o;
                var fs = f != null ? new[] { f } : FINGERS.Where(x => x != "Thumb").ToArray();
                var gs = spread ? new[] { "Proximal" } : g == "all" || shift ? JOINTS : new[] { g };
                foreach (var x in fs) foreach (var y in gs) if (rig.TryGetValue(x, out var r) && r.TryGetValue(y, out var J)) o.Add((x, y, J));
                return o;
            }
            var list = pick(handRig(HP.side));
            if (S.sym) list.AddRange(pick(handRig(HP.side == "Left" ? "Right" : "Left")));
            return new HandDrag
            {
                spread = spread, whole = !spread && (g == "all" || shift),
                list = list.Select(t => { var a = jointAngles(t.Item3); return (t.Item1, t.Item2, t.Item3, a.bend, a.spread); }).ToList(),
            };
        }

        /// <summary>パッドを押した（x, y は画面の点）</summary>
        public void handPointerDown(string zone, double x, double y, bool shift)
        {
            if (zone == null || M == null || S.playing) return;
            var dir = new double[] { 0, 1 };
            if (zone != "palm")
            {
                var p = zone.Split(':'); var F = HAND_DRAW[p[0]];
                double ax0 = F.b[0] - F.t[0], ax1 = F.b[1] - F.t[1], l = Math.Sqrt(ax0 * ax0 + ax1 * ax1);
                dir = p[1] == "spread" ? new[] { ax1 / l, -ax0 / l } : new[] { ax0 / l, ax1 / l };
                if (p[1] == "spread" && dir[0] < 0) dir = new[] { -dir[0], -dir[1] };
            }
            var d = handTargets(zone, shift);
            d.zone = zone; d.x = x; d.y = y; d.dir = dir; d.moved = false;
            HP.drag = d;
        }
        public void handPointerMove(double x, double y)
        {
            var d = HP.drag;
            if (d == null) return;
            double dx = (x - d.x) * (HP.side == "Right" ? -1 : 1), dy = y - d.y;
            if (!d.moved)
            {
                if (Math.Sqrt(dx * dx + dy * dy) < 3) return;
                d.moved = true;
                pushUndo();
            }
            double deg = dx * d.dir[0] + dy * d.dir[1];
            double rad = Math.PI / 180;
            string info = "";
            foreach (var t in d.list)
            {
                var r = d.spread ? RANGE_SPREAD[t.f] : (t.f == "Thumb" ? RANGE_THUMB : RANGE_BEND)[t.g];
                double cur = d.spread ? t.spr : t.bend;
                double v = cur + deg * rad;
                if (S.limits != false) v = clamp(v, Math.Min(r[0] * rad, cur), Math.Max(r[1] * rad, cur));
                if (d.spread) setJointAngles(t.J, t.bend, v);
                else setJointAngles(t.J, v, t.spr);
                S.edited.Add(t.J.i);
                if (info == "") info = $"{(d.zone == "palm" ? "4本" : FINGER_JA[t.f])}{(d.spread ? "の開き" : d.whole ? "" : "の" + JOINT_JA[t.g])} {Math.Round(v / rad)}°";
            }
            HP.info = info;
            requestRedraw?.Invoke();
        }
        public void endHandDrag()
        {
            var d = HP.drag;
            if (d == null) return;
            HP.drag = null;
            if (!d.moved)
            {
                if (d.zone == "palm") return;
                var p = d.zone.Split(':');
                var rig = handRig(HP.side);
                if (rig != null && rig.TryGetValue(p[0], out var r) && r.TryGetValue(p[1] == "spread" ? "Proximal" : p[1], out var J)) select(new Sel { kind = "bone", i = J.i });
                return;
            }
            if (S.autoKey && S.edited.Count > 0) keyBones(S.edited.ToList());
            else { refreshKeysUI?.Invoke(); markDirty(); }
        }
        /// <summary>左手・右手のボタン: 反対の手の、同じ所を選ぶ</summary>
        public void handSwitch(string side)
        {
            if (M == null || S.sel == null || HP.side == side) return;
            if (S.sel.kind == "ik")
            {
                int L = M.limbs.FindIndex(l => l.key == side + "Hand");
                if (L >= 0) select(new Sel { kind = "ik", limb = L });
            }
            else if (S.sel.kind == "bone") select(new Sel { kind = "bone", i = partnerOf(S.sel.i) });
        }
        public void toggleHandPad()
        {
            handPad = !handPad;
            savePref?.Invoke("mt.handPad", handPad ? "1" : "0");
            if (handPad && handSideOfSel() == null) setStatus("手首か指を選ぶと、手のパッドが出ます");
            requestRedraw?.Invoke();
        }
    }
}
