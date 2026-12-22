using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MotionTool.Native
{
    /// <summary>実験的な機能の入切・人型でないモデルの IK・設定を覚える</summary>
    public partial class MtPage
    {
        static readonly Dictionary<string, string> ANIMAL_LEG = new Dictionary<string, string> { ["LeftHand"] = "左前足", ["RightHand"] = "右前足", ["LeftFoot"] = "左後ろ足", ["RightFoot"] = "右後ろ足" };
        /// <summary>肌に効いている骨（重み 0.01 より大きい）。ウィンドウが複製のメッシュから数える</summary>
        public Func<HashSet<int>> weightedBones;

        /// <summary>人型でないモデルの脚と頭を、骨の形から見分ける（試験的）</summary>
        void buildAnimalLimbs()
        {
            int n = M.bones.Count;
            var weighted = weightedBones?.Invoke() ?? new HashSet<int>();
            if (weighted.Count == 0) for (int i = 0; i < n; i++) if (i != M.rootBone) weighted.Add(i);
            var hasW = Enumerable.Range(0, n).Select(i => weighted.Contains(i)).ToArray();
            foreach (var i in Enumerable.Range(0, n).OrderByDescending(i => M.depth[i])) if (hasW[i] && M.parent[i] >= 0) hasW[M.parent[i]] = true;
            int branches(int i) => M.children[i].Count(k => hasW[k]);
            bool leaf(int i) => weighted.Contains(i) && branches(i) == 0;
            var ys = weighted.Select(i => M.restWP[i].y).ToList();
            double minY = ys.Min(), height = ys.Max() - minY;
            if (!(height > 0)) { M.headChain = new List<int>(); return; }
            bool near(int i) => M.restWP[i].y - minY < height * 0.2;
            bool leavesNear(int i)
            {
                var st = new Stack<int>(); st.Push(i);
                while (st.Count > 0) { int j = st.Pop(); if (leaf(j) && !near(j)) return false; foreach (var k in M.children[j].Where(k => hasW[k])) st.Push(k); }
                return true;
            }
            List<int> chainTo(int tip)
            {
                var c = new List<int> { tip };
                for (int i = M.parent[tip]; i >= 0 && i != M.rootBone && branches(i) == 1; i = M.parent[i]) c.Insert(0, i);
                return c;
            }
            var legs = new List<List<int>>(); var seen = new HashSet<int>();
            for (int tip = 0; tip < n; tip++)
            {
                if (!leaf(tip) || !near(tip)) continue;
                var c = chainTo(tip);
                while (c.Count < 3 && M.parent[c[0]] >= 0 && M.parent[c[0]] != M.rootBone && leavesNear(M.parent[c[0]])) c = chainTo(M.parent[c[0]]);
                if (c.Count < 3) continue;
                c = c.Skip(Math.Max(0, c.Count - 4)).ToList();
                double len = 0;
                for (int k = 1; k < c.Count; k++) len += M.restWP[c[k]].DistanceTo(M.restWP[c[k - 1]]);
                if (seen.Contains(c[0]) || len < height * 0.15) continue;
                seen.Add(c[0]);
                legs.Add(c);
            }
            var notHead = new Regex("look|_end$|target|ctrl|ctl|pole|(^|[^a-z])ik([^a-z]|$)", RegexOptions.IgnoreCase);
            var heads = weighted.Where(i => Regex.IsMatch(M.names[i], "head", RegexOptions.IgnoreCase) && !notHead.IsMatch(M.names[i])).ToList();
            // [...Set].sort は入れた順で安定
            int? head = heads.Count > 0 ? heads.Select((v, k) => (v, k)).OrderBy(z => M.depth[z.v]).ThenBy(z => z.k).First().v : (int?)null;

            var center = new V3();
            foreach (var c in legs) center.Add(M.restWP[c[0]]);
            if (legs.Count > 0) center.MultiplyScalar(1.0 / legs.Count);
            var fwd = head != null && legs.Count > 0 ? M.restWP[head.Value].Clone().Sub(center) : new V3(0, 0, 1);
            fwd.y = 0;
            if (fwd.LengthSq() < 1e-12) fwd.Set(0, 0, 1);
            fwd.Normalize();
            var right = fwd.Clone().Cross(new V3(0, 1, 0));
            double ahead(List<int> c) => M.restWP[c[0]].Clone().Sub(center).Dot(fwd);
            legs = legs.Select((c, k) => (c, k)).OrderBy(z => -ahead(z.c)).ThenBy(z => z.k).Select(z => z.c).ToList();
            int nFront = legs.Count >= 4 ? legs.Count / 2 : 0;
            for (int k = 0; k < legs.Count; k++)
            {
                var c = legs[k];
                bool arm = k < nFront;
                string side = sideOf(M.names[c[0]]);
                if (side == "") side = sideOf(M.names[c[c.Count - 1]]);
                if (side == "") side = M.restWP[c[0]].Clone().Sub(center).Dot(right) > 0 ? "Right" : "Left";
                string key = side + (arm ? "Hand" : "Foot");
                if (M.limbs.Any(L => L.key == key)) continue;
                int a = c[0], b = c[1], tipI = c[c.Count - 1];
                int? m = c.Count == 4 ? c[2] : (int?)null;
                var u = M.restWP[b].Clone().Sub(M.restWP[a]); var v = M.restWP[m ?? tipI].Clone().Sub(M.restWP[b]);
                var h = u.Clone().Cross(v);
                if (h.LengthSq() < Math.Pow(Math.Sin(3 * Math.PI / 180) * u.Length() * v.Length(), 2)) h = v.Clone().Normalize().Cross(arm ? fwd : fwd.Clone().Negate());
                var hingeInA = h.Normalize().ApplyQuaternion(M.restWQ[a].Clone().Invert());
                var L = new Limb { key = key, label = ANIMAL_LEG[key], parts = new string[0], arm = arm, a = a, b = b, c = tipI, m = m, hingeInA = hingeInA, animal = true };
                scene.Add(L.target); scene.Add(L.pole);
                M.limbs.Add(L);
            }
            M.animalHead = head;
            var chain = new List<int>();
            if (head != null)
            {
                var hind = M.limbs.Where(L => !L.arm).ToList();
                var roots = (hind.Count > 0 ? hind : M.limbs).Select(L => L.a).ToList();
                for (int i = M.parent[head.Value]; i >= 0 && i != M.rootBone && i != M.hips; i = M.parent[i])
                {
                    if (roots.Any(r => isAncestor(i, r))) break;
                    chain.Insert(0, i);
                }
            }
            M.headChain = chain.Skip(Math.Max(0, chain.Count - 4)).ToList();
        }

        /// <summary>複製ができて、肌に効く骨が分かってから、人型でないモデルの IK を作り直す</summary>
        public void rebuildGenericLimbs()
        {
            if (M == null || !M.generic || !EXPERIMENTAL) return;
            buildLimbs();
            syncLimbs();
        }

        /// <summary>オフにするとき、出ている相手役は消すが、置き場所と動きは保存に残す（オンに戻すと戻る）</summary>
        public void setExperimental(bool on)
        {
            EXPERIMENTAL = on;
            savePref?.Invoke("motiontool.experimental", on ? "1" : "0");
            if (!on && P.M != null)
            {
                var pd = projectData().Obj("pair");
                if (second) switchActor();
                P.restoring = true;
                try { removePair(false); } finally { P.restoring = false; }
                P.pending = pd;
                contact = null;
            }
            else if (on && P.pending != null) restorePair(P.pending);
            if (M != null && M.generic)
            {
                if (ikKeyOfSel() != null) select(null);
                buildLimbs();
                syncLimbs();
                setStatus($"{M.name}  骨{M.bones.Count}本、" + genericNote());
            }
            requestRedraw?.Invoke();
        }

        public void loadSettings()
        {
            EXPERIMENTAL = loadPref?.Invoke("motiontool.experimental") == "1";
            var cfg = Settings.Defaults();
            try
            {
                if (MtJson.Parse(loadPref?.Invoke("motiontool.settings") ?? "null") is JObj saved)
                {
                    if (saved.Obj("mouse") is JObj mo)
                        foreach (var id in Settings.MOUSE_ACTIONS)
                            if (mo.Has(id)) cfg.mouse[id] = mo[id] is JObj b ? new Settings.MB((int)b.Num("button", 0), MtJson.Truthy(b["alt"]), MtJson.Truthy(b["shift"]), MtJson.Truthy(b["ctrl"])) : null;
                    if (saved.Obj("keys") is JObj ko)
                        foreach (var a in Settings.ACTIONS) if (ko[a[0]] is string k) cfg.keys[a[0]] = k;
                    if (saved["savePicker"] is bool sp) cfg.savePicker = sp;
                }
            }
            catch (Exception) { /* 壊れていたら初期設定 */ }
            CFG = cfg;
        }
        public void saveSettings()
        {
            var o = new JObj();
            var mo = new JObj();
            foreach (var id in Settings.MOUSE_ACTIONS)
            {
                var b = CFG.mouse.TryGetValue(id, out var bb) ? bb : null;
                if (b == null) { mo[id] = null; continue; }
                var j = new JObj(); j["button"] = (double)b.button; j["alt"] = b.alt; j["shift"] = b.shift; j["ctrl"] = b.ctrl; mo[id] = j;
            }
            o["mouse"] = mo;
            var ko = new JObj();
            foreach (var a in Settings.ACTIONS) ko[a[0]] = CFG.keys.TryGetValue(a[0], out var k) ? k : "";
            o["keys"] = ko;
            o["savePicker"] = CFG.savePicker;
            savePref?.Invoke("motiontool.settings", MtJson.Stringify(o));
            requestRedraw?.Invoke();
        }
    }
}
