using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MotionTool.Native;
using NUnit.Framework;

namespace MotionTool.Tests
{
    /// <summary>
    /// 元のページ（index.html 071cf99）を Playwright で動かして書き出した期待値（Fixtures~/akane.json）と、C# の移植を比べる。
    /// 期待値は C# からは作らない。許す差: 回転 0.01°、位置 身長の 0.01%。
    /// 期待値の作り直しは scratchpad の pw/dump.js（README の「一致テスト」）。
    /// </summary>
    public partial class NativeMatchTest
    {
        /// <summary>このテストのフォルダ（どこに置いても動くように、asmdef から探す）</summary>
        static readonly string TestDir = System.IO.Path.GetDirectoryName(UnityEditor.AssetDatabase.GUIDToAssetPath(UnityEditor.AssetDatabase.FindAssets("MotionTool.Tests.Editor t:AssemblyDefinitionAsset")[0])).Replace('\\', '/') + "/";
        static readonly string FixDir = TestDir + "Fixtures~/";
        /// <summary>茜犬（CC0）の FBX と FBX名.motiontool.json。https://github.com/quikku/motion-tool の「akane ver1.0/FBX」を Fixtures~ に置くと動く</summary>
        static readonly string Dir = new[] { FixDir + "akane ver1.0/FBX/", "Assets/MotionTool/Web~/akane ver1.0/FBX/" }.FirstOrDefault(d => File.Exists(d + "PC_akane.fbx")) ?? FixDir + "akane ver1.0/FBX/";
        static readonly string Fixture = FixDir + "akane.json";
        const double RotTol = 0.01; // 度
        const double PosTol = 1e-4; // 身長に対して

        static JObj fx;
        MtPage pg;
        Model M => pg.M;
        double height;
        readonly StringBuilder report = new StringBuilder();
        double worstRot, worstPos;

        [OneTimeSetUp]
        public void LoadFixture() => fx = (JObj)MtJson.Parse(File.ReadAllText(Fixture));

        [SetUp]
        public void Open()
        {
            if (!File.Exists(Dir + "PC_akane.fbx")) Assert.Ignore("茜犬の FBX がありません。https://github.com/quikku/motion-tool の「akane ver1.0」を " + FixDir + " に置いてください");
            var bytes = File.ReadAllBytes(Dir + "PC_akane.fbx");
            var info = (JObj)MtJson.Parse(File.ReadAllText(Dir + "PC_akane.fbx.motiontool.json"));
            pg = new MtPage();
            pg.loadModel(FbxScene.Load(bytes), "PC_akane.fbx", info, bytes, null);
            height = M.size / 1.1;
            worstRot = worstPos = 0;
        }

        [TearDown]
        public void Report() => TestContext.WriteLine($"最大の差: 回転 {worstRot:0.######}°、位置 {worstPos * 100:0.######}%（身長に対して）\n" + report);

        // ---------------- 比べる道具 ----------------

        static double[] Arr(object o) => MtJson.Doubles(o);
        static Q Qa(object o) => new Q().FromArray(Arr(o));
        static V3 Va(object o) => new V3().FromArray(Arr(o));

        void SameQ(Q want, Q got, string what)
        {
            double d = Math.Abs(want.Dot(got) / (want.Length() * got.Length()));
            double deg = 2 * Math.Acos(Math.Min(1, d)) * 180 / Math.PI;
            worstRot = Math.Max(worstRot, deg);
            if (deg > RotTol) Assert.Fail($"{what}: 回転が {deg:0.#####}° 違う（期待 {want} / 実際 {got}）");
        }
        void SameV(V3 want, V3 got, string what, bool isDir = false)
        {
            double d = want.DistanceTo(got) / (isDir ? 1 : height);
            if (!isDir) worstPos = Math.Max(worstPos, d);
            if (d > (isDir ? 1.75e-4 : PosTol)) Assert.Fail($"{what}: {(isDir ? "向き" : "位置")}が {d:0.########} 違う（期待 {want} / 実際 {got}）");
        }
        void SameBones(JObj exp, string what) { SameBonesQ(exp.Arr("q"), what); SameBonesP(exp.Arr("p"), what); }
        void SameBonesQ(List<object> qs, string what) { for (int i = 0; i < M.bones.Count; i++) SameQ(Qa(qs[i]), M.bones[i].quaternion, $"{what} {M.names[i]}"); }
        void SameBonesP(List<object> ps, string what) { for (int i = 0; i < M.bones.Count; i++) SameV(Va(ps[i]), M.bones[i].position, $"{what} {M.names[i]}"); }

        /// <summary>JSON どうしを比べる。数は 1e-6 まで（r6 で丸めてあるため）。rot は 4 つずつクォータニオンとして比べる</summary>
        void SameJson(object want, object got, string path)
        {
            switch (want)
            {
                case JObj wo:
                    Assert.IsInstanceOf<JObj>(got, path);
                    var go = (JObj)got;
                    CollectionAssert.AreEquivalent(wo.Keys.ToList(), go.Keys.ToList(), path + " のキー");
                    foreach (var kv in wo)
                    {
                        if ((kv.Key == "rot" || kv.Key == "q") && kv.Value is List<object> wl && wl.Count % 4 == 0)
                        {
                            var gl = (List<object>)go[kv.Key];
                            Assert.AreEqual(wl.Count, gl.Count, path + "." + kv.Key);
                            for (int k = 0; k < wl.Count; k += 4)
                                SameQ(new Q().FromArray(Arr(wl), k), new Q().FromArray(Arr(gl), k), $"{path}.{kv.Key}[{k / 4}]");
                        }
                        else SameJson(kv.Value, go[kv.Key], path + "." + kv.Key);
                    }
                    return;
                case List<object> wl2:
                    Assert.IsInstanceOf<List<object>>(got, path);
                    var gl2 = (List<object>)got;
                    Assert.AreEqual(wl2.Count, gl2.Count, path + " の数");
                    for (int k = 0; k < wl2.Count; k++) SameJson(wl2[k], gl2[k], $"{path}[{k}]");
                    return;
                case double wd:
                    Assert.IsInstanceOf<double>(got, path);
                    double gd = (double)got;
                    double tol = path.EndsWith("hipsPos]") || path.Contains(".hipsPos[") || path.Contains(".rest[") || path.Contains(".p[") ? height * PosTol : 1.5e-6;
                    if (Math.Abs(wd - gd) > tol) Assert.Fail($"{path}: {wd} と {gd}");
                    return;
                default:
                    Assert.AreEqual(want, got, path);
                    return;
            }
        }

        // ---------------- 入力を C# に入れる ----------------

        void Load(JObj inp, bool loop)
        {
            var D = pg.D;
            D.frameCount = 48; D.loop = loop; D.fps = 30; D.name = "Test";
            D.tracks.Clear(); D.shapes.Clear(); D.interp.Clear();
            D.breath = Doc.NewBreath();
            foreach (JObj t in inp.Arr("tracks"))
                D.tracks.Set((int)t.Num("bone"), new Track { keys = t.Arr("keys").Cast<JObj>().Select(k => new Key { f = k.Num("f"), q = Qa(k["q"]), p = k["p"] != null ? Va(k["p"]) : null }).ToList() });
            foreach (List<object> e in inp.Arr("interp")) D.interp.Set((int)(double)e[0], (int)(double)e[1]);
            foreach (JObj s in inp.Arr("shapes"))
                D.shapes.Set(s.Str("id"), new Track { keys = s.Arr("keys").Cast<JObj>().Select(k => new Key { f = k.Num("f"), v = k.Num("v") }).ToList() });
            pg.docVer++;
        }

        // ---------------- テスト ----------------

        [Test]
        public void Rig()
        {
            var r = fx.Obj("rig");
            Assert.AreEqual(r.Arr("names").Cast<string>().ToArray(), M.names, "骨の名前と順");
            Assert.AreEqual(Arr(r["parent"]).Select(x => (int)x).ToArray(), M.parent, "親");
            Assert.AreEqual(r.Num("hips"), M.hips);
            Assert.AreEqual(r.Num("rootBone"), M.rootBone);
            Assert.AreEqual(r.Num("size"), M.size, 1e-12, "大きさ");
            Assert.AreEqual(r.Str("status"), pg.status, "状態の欄");
            for (int i = 0; i < M.bones.Count; i++)
            {
                SameQ(Qa(r.Arr("restQ")[i]), M.restQ[i], "restQ " + M.names[i]);
                SameQ(Qa(r.Arr("restWQ")[i]), M.restWQ[i], "restWQ " + M.names[i]);
                SameV(Va(r.Arr("restP")[i]), M.restP[i], "restP " + M.names[i]);
                SameV(Va(r.Arr("restWP")[i]), M.restWP[i], "restWP " + M.names[i]);
            }
            var human = r.Arr("human").Cast<List<object>>().Select(e => $"{e[0]}:{e[1]}").ToList();
            Assert.AreEqual(human, M.human.Select(kv => $"{kv.Key}:{kv.Value}").ToList(), "人型の骨（順も）");
            Assert.AreEqual(r.Str("humanFrom"), M.humanFrom);
            var limbs = r.Arr("limbs").Cast<JObj>().ToList();
            Assert.AreEqual(limbs.Count, M.limbs.Count);
            for (int k = 0; k < limbs.Count; k++)
            {
                var L = M.limbs[k]; var e = limbs[k];
                Assert.AreEqual(e.Str("key"), L.key);
                Assert.AreEqual(new[] { e.Num("a"), e.Num("b"), e.Num("c") }, new double[] { L.a, L.b, L.c });
                SameV(Va(e["hingeInA"]), L.hingeInA, L.key + " ヒンジ", true);
                var v = e.Obj("view");
                Assert.AreEqual(v == null, L.view == null, L.key + " view");
                if (v == null) continue;
                SameV(Va(v["uA"]), L.view.uA, L.key + " uA", true);
                SameV(Va(v["uB"]), L.view.uB, L.key + " uB", true);
                SameV(Va(v["hB"]), L.view.hB, L.key + " hB", true);
                SameV(Va(v["lB"]), L.view.lB, L.key + " lB", true);
                SameV(Va(v["mC"]), L.view.mC, L.key + " mC", true);
                Assert.AreEqual(v.Num("k1"), L.view.k1, 1e-12);
                Assert.AreEqual(v.Num("k2"), L.view.k2, 1e-12);
                if (v["tauRest"] is double tr) Assert.AreEqual(tr, L.view.tauRest, RotTol * Math.PI / 180, L.key + " tauRest");
            }
            var dof = r.Arr("dof").Cast<List<object>>().ToList();
            Assert.AreEqual(dof.Count, M.dof.Count, "自由度の数");
            foreach (var e in dof)
            {
                int i = (int)(double)e[0];
                Assert.IsTrue(M.dof.ContainsKey(i), "自由度 " + M.names[i]);
                var d = M.dof[i];
                Assert.AreEqual(e[1], d.kind, M.names[i]);
                SameV(Va(e[2]), d.axis, M.names[i] + " 軸", true);
                if (e[3] != null) SameV(Va(e[3]), d.hinge, M.names[i] + " ヒンジ", true);
            }
            var ro = r.Arr("restOffset").Cast<List<object>>().ToList();
            Assert.AreEqual(ro.Select(e => (int)(double)e[0]).ToList(), M.restOffset.Keys.ToList(), "restOffset の骨と順");
            foreach (var e in ro) SameQ(Qa(e[1]), M.restOffset.Get((int)(double)e[0]), "restOffset");
            var po = r.Arr("playOffsets").Cast<List<object>>().ToList();
            Assert.AreEqual(po.Count, M.playOffsets.Count);
            foreach (var e in po) SameV(Va(e[1]), M.playOffsets[(int)(double)e[0]], "playOffset");
            Assert.AreEqual(r.Arr("shapes").Cast<string>().ToList(), M.shapes.Select(s => s.id).ToList(), "シェイプキー");
        }

        [Test]
        public void Interpolation([Values(true, false)] bool loop)
        {
            var exp = fx.Obj("interp").Obj(loop ? "loop" : "once");
            var inp = fx.Obj("interpInput");
            Load(inp, loop);
            var samples = Arr(fx["samples"]);
            var poses = exp.Arr("poses").Cast<JObj>().ToList();
            var shapeIds = inp.Arr("shapes").Cast<JObj>().Select(s => s.Str("id")).ToList();
            for (int k = 0; k < samples.Length; k++)
            {
                pg.poseAt(samples[k]);
                SameBones(poses[k], $"f={samples[k]}");
                var sv = Arr(poses[k]["shapes"]);
                for (int j = 0; j < shapeIds.Count; j++)
                {
                    var s = M.shapeById[shapeIds[j]];
                    Assert.AreEqual(sv[j], s.mesh.morphTargetInfluences[s.idx], 1e-9, $"f={samples[k]} {shapeIds[j]}");
                }
            }
        }

        [Test]
        public void BuildFile([Values(true, false)] bool loop)
        {
            var exp = fx.Obj("interp").Obj(loop ? "loop" : "once");
            Load(fx.Obj("interpInput"), loop);
            SameJson(exp["file"], pg.buildFile(), "file");
        }

        [Test]
        public void DocData([Values(true, false)] bool loop)
        {
            var exp = fx.Obj("interp").Obj(loop ? "loop" : "once");
            Load(fx.Obj("interpInput"), loop);
            SameJson(exp["doc"], pg.docData(), "doc");
            // JS と同じ文字になるか（.sismotion をどちらでも開けるように）。数の書き方まで同じなら同じ文字になる
            var docText = MtJson.Stringify(pg.docData());
            Assert.IsTrue(docText.StartsWith("{\"format\":\"SisMotion\",\"version\":1,\"model\":\"PC_akane.fbx\""), docText.Substring(0, 80));
        }

        [Test]
        public void Breath()
        {
            Load(fx.Obj("interpInput"), true);
            var b = fx.Obj("breath");
            pg.D.breath = b.Obj("breath").Clone();
            foreach (JObj p in b.Arr("poses"))
            {
                pg.poseAt(p.Num("f"), true);
                SameBonesQ(p.Arr("q"), $"呼吸 f={p.Num("f")}");
            }
            SameJson(b["file"], pg.buildFile(), "breath.file");
        }

        [Test]
        public void Limits([Values(true, false)] bool on)
        {
            Load(fx.Obj("interpInput"), true);
            var inp = fx.Arr("limitInput");
            var exp = fx.Obj("limits").Arr(on ? "on" : "off").Cast<JObj>().ToList();
            pg.S.limits = on;
            for (int i = 0; i < M.bones.Count; i++)
            {
                pg.poseAt(0);
                var b = M.bones[i];
                b.quaternion.Copy(Qa(inp[i]).Multiply(M.restQ[i]));
                b.UpdateMatrixWorld(true);
                bool changed = pg.constrainBone(i);
                Assert.AreEqual(exp[i]["changed"], changed, "変えたか " + M.names[i]);
                SameQ(Qa(exp[i]["q"]), b.quaternion, (on ? "上限 " : "自由度 ") + M.names[i]);
            }
        }

        [Test]
        public void UnityView()
        {
            Load(fx.Obj("interpInput"), true);
            var e = fx.Obj("unityView");
            pg.poseAt(e.Num("f"));
            var saved = pg.applyUnityView();
            SameBones(e, "再生の姿");
            pg.restoreUnityView(saved);
        }

        [Test]
        public void IK()
        {
            Load(fx.Obj("interpInput"), true);
            pg.goFrame(13);
            var ikIn = fx.Arr("ikInput").Cast<JObj>().ToList();
            var ik = fx.Arr("ik").Cast<List<object>>().ToList();
            for (int k = 0; k < M.limbs.Count; k++)
            {
                var L = M.limbs[k]; var inp = ikIn[k];
                L.target.position.Add(Va(inp["dp"]));
                L.target.quaternion.Premultiply(Qa(inp["dq"]));
                if (inp["pole"] != null) L.pole.position.Add(Va(inp["pole"]));
                pg.solveLimb(L);
                SameBonesQ(ik[k], "IK " + L.key);
            }
            var hi = fx.Obj("headInput");
            pg.HEADIK_target.position.Add(Va(hi["dp"]));
            pg.HEADIK_target.quaternion.Premultiply(Qa(hi["dq"]));
            pg.solveHeadIK();
            SameBonesQ(fx.Arr("head"), "頭の IK");

            var chain = pg.spineChain();
            pg.HIPSIK_chestQ = MtPage.wq(M.bones[chain[chain.Count - 1]]);
            var hp = fx.Obj("hipsInput");
            pg.HIPSIK_target.position.Add(Va(hp["dp"]));
            pg.HIPSIK_target.quaternion.Premultiply(Qa(hp["dq"]));
            pg.solveHipsIK();
            SameBones(fx.Obj("hips"), "腰の IK");

            pg.syncLook();
            pg.LOOK_target.position.Add(Va(fx.Obj("lookInput")["dp"]));
            pg.solveLook();
            SameBonesQ(fx.Arr("look"), "視線");

            pg.goFrame(20);
            int sp = M.H("Spine").Value;
            MtPage.setWorldQuat(M.bones[sp], Qa(fx.Obj("pinInput")["dq"]).Multiply(MtPage.wq(M.bones[sp])));
            pg.followPins(new List<int> { sp });
            SameBones(fx.Obj("pins"), "固定した IK");
        }

        [Test]
        public void Retarget()
        {
            Load(fx.Obj("interpInput"), true);
            var doc = pg.docData();
            doc["model"] = "Other.fbx";
            var rp = pg.readProject(doc);
            var exp = fx.Arr("retarget").Cast<List<object>>().ToList();
            Assert.AreEqual(exp.Select(e => (int)(double)e[0]).ToList(), rp.doc.tracks.Keys.ToList(), "写し替えた骨と順");
            foreach (var e in exp)
            {
                int i = (int)(double)e[0];
                var keys = ((List<object>)e[1]).Cast<JObj>().ToList();
                var got = rp.doc.tracks.Get(i).keys;
                Assert.AreEqual(keys.Count, got.Count);
                for (int k = 0; k < keys.Count; k++)
                {
                    Assert.AreEqual(keys[k].Num("f"), got[k].f);
                    SameQ(Qa(keys[k]["q"]), got[k].q, $"写し替え {M.names[i]} f={got[k].f}");
                    Assert.AreEqual(keys[k]["p"] == null, got[k].p == null);
                    if (got[k].p != null) SameV(Va(keys[k]["p"]), got[k].p, $"写し替え {M.names[i]}");
                }
            }
        }

        [Test]
        public void FromPoses()
        {
            Load(fx.Obj("interpInput"), true);
            var file = pg.buildFile();
            file.Remove("tracks"); file.Remove("shapes");
            pg.S.dirty = false;
            pg.applyMotionJson(file, "FromPoses.motion.json");
            var e = fx.Obj("fromPoses");
            Assert.AreEqual(e.Str("status"), pg.status);
            var exp = e.Arr("tracks").Cast<List<object>>().ToList();
            Assert.AreEqual(exp.Select(x => (int)(double)x[0]).ToList(), pg.D.tracks.Keys.ToList(), "骨と順");
            foreach (var x in exp)
            {
                int i = (int)(double)x[0];
                var keys = ((List<object>)x[1]).Cast<JObj>().ToList();
                var got = pg.D.tracks.Get(i).keys;
                Assert.AreEqual(keys.Count, got.Count, M.names[i]);
                for (int k = 0; k < keys.Count; k++)
                {
                    SameQ(Qa(keys[k]["q"]), got[k].q, $"起こしたキー {M.names[i]} f={got[k].f}");
                    if (got[k].p != null) SameV(Va(keys[k]["p"]), got[k].p, $"起こしたキー {M.names[i]}");
                }
            }
            Assert.AreEqual(e.Arr("interp").Cast<List<object>>().Select(p => $"{p[0]}:{p[1]}").ToList(), pg.D.interp.Select(kv => $"{(double)kv.Key}:{(double)kv.Value}").ToList());
        }

        [Test]
        public void JsonNumbers()
        {
            // JS の Number#toString と同じ書き方
            var cases = new Dictionary<double, string>
            {
                [0.1] = "0.1", [1e-7] = "1e-7", [123456789012345680000.0] = "123456789012345680000", [1e21] = "1e+21", [-0.000001] = "-0.000001",
                [0.30000000000000004] = "0.30000000000000004", [5e-324] = "5e-324", [1.7976931348623157e308] = "1.7976931348623157e+308", [48] = "48", [2.5e-7] = "2.5e-7",
            };
            foreach (var kv in cases) Assert.AreEqual(kv.Value, MtJson.Num(kv.Key));
            // ページが JSON.stringify で書いた文字を読んで書き直すと、同じ文字になる（数・キーの順・エスケープ）
            foreach (var which in new[] { "loop", "once" })
                foreach (var k in new[] { "docText", "fileText" })
                {
                    string js = fx.Obj("interp").Obj(which).Str(k);
                    Assert.AreEqual(js, MtJson.Stringify(MtJson.Parse(js)), which + " " + k);
                }
        }
    
        // ---------------- ギズモ・視点・クリック（Fixtures~/akane_gizmo.json、pw/gizmo.js） ----------------

        /// <summary>元のページを本物のマウスで操作した記録を、同じ順でなぞる。ページは操作の間に 2 フレーム回る</summary>
        [Test]
        public void Gizmo()
        {
            var g = (JObj)MtJson.Parse(File.ReadAllText(FixDir + "akane_gizmo.json"));
            var rect = g.Obj("info").Obj("rect");
            var prefs = new Dictionary<string, string>();
            pg = new MtPage { loadPref = k => prefs.TryGetValue(k, out var v) ? v : null, savePref = (k, v) => prefs[k] = v };
            pg.InitView();
            pg.resize(Math.Round(MtJson.D(rect["width"])), Math.Round(MtJson.D(rect["height"])), MtJson.D(rect["width"]), MtJson.D(rect["height"]));
            var bytes = File.ReadAllBytes(Dir + "PC_akane.fbx");
            var info = (JObj)MtJson.Parse(File.ReadAllText(Dir + "PC_akane.fbx.motiontool.json"));
            pg.loadModel(FbxScene.Load(bytes), "PC_akane.fbx", info, bytes, null);
            height = M.size / 1.1;
            void Frame() { pg.tick(1 / 60.0); pg.afterRender(); }
            Frame(); Frame();
            var cam0 = g.Obj("info").Obj("cam");
            SameV(Va(cam0["p"]), pg.camera.position, "最初のカメラ");
            SameQ(Qa(cam0["q"]), pg.camera.quaternion, "最初のカメラ");
            SameV(Va(cam0["target"]), pg.orbit.target, "最初の注視点");
            Assert.AreEqual(MtJson.D(cam0["near"]), pg.camera.near, 1e-12);
            bool pressed = false;
            var steps = g.Arr("steps"); var states = g.Arr("states");
            for (int s = 0; s < steps.Count; s++)
            {
                var step = (JObj)steps[s];
                string name = (string)step["name"];
                foreach (List<object> e in step.Arr("ev"))
                {
                    switch ((string)e[0])
                    {
                        case "move": pg.viewPointerMove(MtJson.D(e[1]), MtJson.D(e[2]), pressed); break;
                        case "drag": pg.viewPointerMove(MtJson.D(e[1]), MtJson.D(e[2]), true); break;
                        case "down": pg.viewPointerDown((int)MtJson.D(e[1]), MtJson.D(e[2]), MtJson.D(e[3]), false, false, false); pressed = true; break;
                        case "up": pg.viewPointerUp((int)MtJson.D(e[1]), MtJson.D(e[2]), MtJson.D(e[3])); pressed = false; break;
                        case "wheel": pg.viewWheel(MtJson.D(e[1])); break;
                        case "key":
                            {
                                string a = pg.CFG.actionOf((string)e[1]);
                                pg.RUN()[a]();
                                break;
                            }
                    }
                    Frame(); Frame();
                }
                var st = (JObj)states[s];
                var sel = st.Obj("sel");
                Assert.IsNotNull(pg.S.sel, name + " の選択");
                Assert.AreEqual((string)sel["kind"], pg.S.sel.kind, name + " の選択");
                if ((string)sel["kind"] == "bone") Assert.AreEqual((int)MtJson.D(sel["i"]), pg.S.sel.i, name + " の選択");
                else Assert.AreEqual((int)MtJson.D(sel["limb"]), pg.S.sel.limb, name + " の選択");
                SameBonesQ(st.Arr("q"), name);
                SameBonesP(st.Arr("p"), name);
                var tg = st.Arr("targets");
                for (int li = 0; li < M.limbs.Count; li++)
                {
                    var t = (List<object>)tg[li];
                    SameV(Va(t[0]), M.limbs[li].target.position, $"{name} {M.limbs[li].key} の的");
                    SameQ(Qa(t[1]), M.limbs[li].target.quaternion, $"{name} {M.limbs[li].key} の的");
                    SameV(Va(t[2]), M.limbs[li].pole.position, $"{name} {M.limbs[li].key} のポール");
                }
                var cam = st.Obj("cam");
                SameV(Va(cam["p"]), pg.camera.position, name + " カメラ");
                SameQ(Qa(cam["q"]), pg.camera.quaternion, name + " カメラ");
                SameV(Va(cam["target"]), pg.orbit.target, name + " 注視点");
                Assert.AreEqual((int)MtJson.D(st["keys"]), pg.allKeyFrames().Count, name + " のキーの数");
                CollectionAssert.AreEquivalent(st.Arr("tracks").Select(x => (int)MtJson.D(x)).ToList(), pg.D.tracks.Keys.ToList(), name + " のキーのある骨");
                report.AppendLine($"{name}: 一致");
            }
        }
}
}
