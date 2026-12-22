using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MotionTool.Native;
using NUnit.Framework;

namespace MotionTool.Tests
{
    /// <summary>手順 3・4 の一致テスト。期待値は Fixtures~/akane_step34.json（scratchpad の pw/dump34.js で、元のページから書き出した）</summary>
    public partial class NativeMatchTest
    {
        static JObj fx34;
        static JObj Fx34 => fx34 ??= (JObj)MtJson.Parse(File.ReadAllText(FixDir + "akane_step34.json"));

        /// <summary>選ぶにはギズモが要る（元のページと同じく、表示を作ってからモデルを読む）</summary>
        void OpenWithView()
        {
            var bytes = File.ReadAllBytes(Dir + "PC_akane.fbx");
            var info = (JObj)MtJson.Parse(File.ReadAllText(Dir + "PC_akane.fbx.motiontool.json"));
            var prefs = new Dictionary<string, string>();
            pg = new MtPage { loadPref = k => prefs.TryGetValue(k, out var v) ? v : null, savePref = (k, v) => prefs[k] = v };
            pg.InitView();
            pg.loadModel(FbxScene.Load(bytes), "PC_akane.fbx", info, bytes, null);
        }

        void Load34(bool loop)
        {
            var D = pg.D;
            D.frameCount = 48; D.loop = loop; D.fps = 30; D.name = "Test";
            D.tracks.Clear(); D.shapes.Clear(); D.interp.Clear();
            D.breath = Doc.NewBreath();
            D.natural = null;
            foreach (JObj t in Fx34.Obj("input").Arr("tracks"))
                D.tracks.Set((int)t.Num("bone"), new Track { keys = t.Arr("keys").Cast<JObj>().Select(k => new Key { f = k.Num("f"), q = Qa(k["q"]), p = k["p"] != null ? Va(k["p"]) : null }).ToList() });
            pg.docVer++;
            pg.S.autoKey = false; pg.S.sym = false; pg.S.falloff = false;
        }

        [Test]
        public void MirrorPose([Values("all", "L2R", "R2L")] string mode)
        {
            Load34(true); pg.goFrame(16);
            pg.mirrorPose(mode);
            SameBones(Fx34.Obj("mirror").Obj(mode), "反転 " + mode);
        }

        [Test]
        public void MirrorSelected()
        {
            var e = Fx34.Obj("mirror").Obj("sel");
            OpenWithView();
            Load34(true); pg.goFrame(16);
            pg.select(new Sel { kind = "bone", i = (int)e.Num("bone") });
            pg.mirrorPose("sel");
            SameBones(e, "選んだ骨を反対側へ");
        }

        [Test]
        public void PastePose()
        {
            OpenWithView();
            Load34(true); pg.goFrame(8);
            pg.select(null);
            pg.copyPose();
            pg.goFrame(32);
            pg.pastePose(true);
            SameBones(Fx34.Obj("pasteMirror"), "反転して貼り付け");
            pg.goFrame(32);
            pg.pastePose(false);
            SameBones(Fx34.Obj("paste"), "貼り付け");
        }

        [Test]
        public void Symmetry()
        {
            var e = Fx34.Obj("sym");
            Load34(true); pg.goFrame(24);
            pg.S.sym = true;
            foreach (JObj s in e.Arr("input"))
            {
                int i = (int)s.Num("bone");
                MtPage.setWorldQuat(M.bones[i], Qa(s["dq"]).Multiply(MtPage.wq(M.bones[i])));
                pg.constrainBone(i);
                pg.mirrorBoneEdit(i);
            }
            pg.S.sym = false;
            SameBonesQ(e.Arr("q"), "対称");
        }

        [Test]
        public void Falloff()
        {
            var e = Fx34.Obj("falloff");
            Load34(false); pg.goFrame(e.Num("frame"));
            pg.S.falloff = true; pg.S.falloffR = e.Num("R");
            int fi = (int)e.Num("bone"), hi = M.hips;
            M.bones[fi].quaternion.Premultiply(Qa(e["dq"])); M.bones[fi].UpdateMatrixWorld(true);
            M.bones[hi].position.Add(Va(e["hipsAdd"]).MultiplyScalar(M.size));
            pg.keyBones(new List<int> { fi, hi });
            pg.S.falloff = false;
            foreach (List<object> t in e.Arr("tracks"))
            {
                int i = (int)MtJson.D(t[0]);
                var want = ((List<object>)t[1]).Cast<JObj>().ToList();
                var got = pg.D.tracks.Get(i).keys;
                Assert.AreEqual(want.Count, got.Count, "キーの数 " + M.names[i]);
                for (int k = 0; k < want.Count; k++)
                {
                    Assert.AreEqual(want[k].Num("f"), got[k].f, "フレーム");
                    SameQ(Qa(want[k]["q"]), got[k].q, $"伝染 {M.names[i]} f={got[k].f}");
                    if (want[k]["p"] != null) SameV(Va(want[k]["p"]), got[k].p, $"伝染 {M.names[i]} f={got[k].f}");
                }
            }
        }

        [Test]
        public void HandPadAngles([Values("Left", "Right")] string side)
        {
            Load34(true); pg.goFrame(16);
            var rig = pg.handRig(side);
            var want = Fx34.Obj("hand").Arr(side).Cast<JObj>().ToList();
            var got = rig.SelectMany(f => f.Value.Select(g => (f: f.Key, g: g.Key, J: g.Value))).ToList();
            Assert.AreEqual(want.Count, got.Count, "関節の数");
            const double angTol = RotTol * Math.PI / 180;
            for (int k = 0; k < want.Count; k++)
            {
                var w = want[k]; var (f, g, J) = got[k];
                string what = $"{side}{f}{g}";
                Assert.AreEqual(w.Str("f") + w.Str("g"), f + g, "関節の順");
                Assert.AreEqual(w.Str("kind"), J.kind, what + " の種類");
                var b0 = Arr(w["before"]); var set = Arr(w["set"]); var a1 = Arr(w["after"]);
                var before = pg.jointAngles(J);
                Assert.AreEqual(b0[0], before.bend, angTol, what + " 曲げ"); Assert.AreEqual(b0[1], before.spread, angTol, what + " 開き");
                pg.setJointAngles(J, set[0], set[1]);
                SameQ(Qa(w["q"]), M.bones[J.i].quaternion, what);
                var after = pg.jointAngles(J);
                Assert.AreEqual(a1[0], after.bend, angTol, what + " 曲げ（後）"); Assert.AreEqual(a1[1], after.spread, angTol, what + " 開き（後）");
            }
        }

        [Test]
        public void Natural([Values("all", "foot", "lag")] string name, [Values(true, false)] bool loop)
        {
            var e = Fx34.Obj("nat").Obj(name + (loop ? ".loop" : ".once"));
            Load34(loop);
            pg.EXPERIMENTAL = true;
            pg.D.natural = e.Obj("natural").Clone();
            pg.docVer++;
            var c = pg.natData();
            Assert.AreEqual((int)e.Num("legs"), c.legs.Count, "着く足の数");
            CollectionAssert.AreEqual(Arr(e["lagBones"]).Select(x => (int)x).ToList(), c.lagBones, "遅れる骨");
            foreach (JObj p in e.Arr("poses"))
            {
                pg.poseAt(p.Num("f"), true);
                SameBones(p, $"補正 {name} f={p.Num("f")}");
            }
            SameJson(e["file"], pg.buildFile(), "nat.file");
        }
    }
}
