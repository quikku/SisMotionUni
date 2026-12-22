using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Video;

namespace MotionTool.Native
{
    /// <summary>動画（3D の横に並べて、タイムラインと一緒に動かす）と、補正の床の印</summary>
    public sealed partial class MtWindow
    {
        [NonSerialized] bool videoOn;
        Rect videoRect;
        [NonSerialized] VideoPlayer vp;
        [NonSerialized] Texture2D vImage;
        [NonSerialized] string vName = "", vPath;
        [NonSerialized] double vOffset;
        [NonSerialized] bool vPrepared;
        [NonSerialized] int vLastFrame = -1; [NonSerialized] bool vLastPlaying;
        float vWidth = -1; bool vMirror, vMuted = true; bool vPrefsLoaded;

        void VideoPrefs()
        {
            if (vPrefsLoaded) return;
            vPrefsLoaded = true;
            vWidth = 420; vMirror = false; vMuted = true;
            try
            {
                if (MtJson.Parse(EditorPrefs.GetString(PrefKey + "mt.video", "null")) is JObj o)
                {
                    vWidth = (float)o.Num("width", 420);
                    vMirror = MtJson.Truthy(o["mirror"]);
                    vMuted = !(o["muted"] is bool m && !m);
                }
            }
            catch (Exception) { /* 初期のまま */ }
        }
        void SaveVideoPrefs()
        {
            var o = new JObj(); o["width"] = (double)vWidth; o["mirror"] = vMirror; o["muted"] = vMuted;
            EditorPrefs.SetString(PrefKey + "mt.video", MtJson.Stringify(o));
        }
        float VideoWidth(float W) { VideoPrefs(); return Mathf.Clamp(vWidth, 200, Mathf.Max(200, W * 0.7f)); }
        void ToggleVideo() { videoOn = !videoOn; Repaint(); }

        bool HasVideo => vp != null && vPrepared && vImage == null;
        double VDuration => HasVideo ? vp.length : 0;
        double VideoTimeOf(double f) => vOffset + f / pg.D.fps;

        void OpenVideo(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            CloseVideo();
            vPath = path; vName = Path.GetFileName(path);
            vOffset = 0;
            bool image = System.Text.RegularExpressions.Regex.IsMatch(path, "\\.(png|jpe?g|webp|bmp|gif|tga)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (image)
            {
                vImage = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                try { vImage.LoadImage(File.ReadAllBytes(path)); }
                catch (Exception e) { pg.setStatus("開けません: " + e.Message, true); }
                Repaint();
                return;
            }
            var go = EditorUtility.CreateGameObjectWithHideFlags("MotionTool Video", HideFlags.HideAndDontSave, typeof(VideoPlayer));
            vp = go.GetComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.source = VideoSource.Url;
            vp.url = path;
            vp.renderMode = VideoRenderMode.APIOnly;
            vp.audioOutputMode = VideoAudioOutputMode.Direct;
            vp.isLooping = false;
            vp.skipOnDrop = true;
            vp.prepareCompleted += p => { vPrepared = true; vp.SetDirectAudioMute(0, vMuted); VideoFollow(true); Repaint(); };
            vp.errorReceived += (p, msg) => { pg.setStatus("動画を開けません: " + msg, true); Repaint(); };
            vp.Prepare();
            Repaint();
        }
        void CloseVideo()
        {
            if (vp != null) { UnityEngine.Object.DestroyImmediate(vp.gameObject); vp = null; }
            if (vImage != null) { UnityEngine.Object.DestroyImmediate(vImage); vImage = null; }
            vPrepared = false;
            vName = ""; vPath = null;
        }

        void SeekVideo(double t)
        {
            if (!HasVideo) return;
            double d = vp.length;
            vp.time = MtPage.clamp(t, 0, Math.Max(0, d - 0.001));
            if (!vp.isPlaying) { vp.Play(); vp.Pause(); }
        }
        void VideoFollow(bool force = false)
        {
            if (!HasVideo || pg?.M == null || pg.S.playing) return;
            if (!force && pg.S.frame == vLastFrame) return;
            vLastFrame = pg.S.frame;
            SeekVideo(VideoTimeOf(pg.S.frame));
        }
        /// <summary>毎回（EditorApplication.update）: 再生の始め・終わりと、遅れたときの合わせ直し</summary>
        void VideoTick()
        {
            if (!HasVideo || pg?.M == null) return;
            var S = pg.S;
            if (S.playing != vLastPlaying)
            {
                vLastPlaying = S.playing;
                if (S.playing) { SeekVideo(VideoTimeOf(S.playT)); if (VideoTimeOf(S.playT) < vp.length) vp.Play(); }
                else { vp.Pause(); vLastFrame = -1; }
            }
            if (S.playing)
            {
                double t = VideoTimeOf(S.playT);
                if (t < 0 || t >= vp.length) { if (vp.isPlaying) vp.Pause(); SeekVideo(t); return; }
                if (Math.Abs(vp.time - t) > 0.15) vp.time = t;
                if (!vp.isPlaying) vp.Play();
            }
            else VideoFollow();
        }

        bool vResizing; float vResizeX0, vResizeW0;
        void VideoPane(Rect r)
        {
            var e = Event.current;
            if (e.type == EventType.Repaint) { Fill(r, Css.panel); Fill(new Rect(r.x, r.y, 1, r.height), Css.line); }
            // 幅（左の縁をドラッグ）
            var rz = new Rect(r.x - 4, r.y, 7, r.height);
            EditorGUIUtility.AddCursorRect(rz, MouseCursor.ResizeHorizontal);
            int rid = GUIUtility.GetControlID("mtVResize".GetHashCode(), FocusType.Passive, rz);
            if (modal == null)
            {
                if (e.type == EventType.MouseDown && e.button == 0 && rz.Contains(e.mousePosition)) { GUIUtility.hotControl = rid; vResizing = true; vResizeX0 = e.mousePosition.x; vResizeW0 = r.width; e.Use(); }
                else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == rid) { vWidth = Mathf.Clamp(vResizeW0 - (e.mousePosition.x - vResizeX0), 200, position.width * 0.7f); e.Use(); Repaint(); }
                else if (e.type == EventType.MouseUp && GUIUtility.hotControl == rid) { GUIUtility.hotControl = 0; vResizing = false; SaveVideoPrefs(); e.Use(); }
            }
            if (e.type == EventType.Repaint && rz.Contains(e.mousePosition) || vResizing) { if (e.type == EventType.Repaint) Fill(new Rect(r.x - 4, r.y, 7, r.height), Css.accent); }

            bool vid = vImage == null;
            float y = r.y + 4;
            var f = new Flow(r.x + 6, y, r.xMax - 6);
            if (Button(f.Next(BtnW("開く")), "開く") && modal == null)
            {
                string p = EditorUtility.OpenFilePanelWithFilters("動画か画像", EditorPrefs.GetString(PrefKey + "videoDir", ""), new[] { "動画・画像", "mp4,webm,mov,mkv,avi,m4v,png,jpg,jpeg,webp,bmp,tga", "すべて", "*" });
                if (!string.IsNullOrEmpty(p)) { EditorPrefs.SetString(PrefKey + "videoDir", Path.GetDirectoryName(p)); OpenVideo(p); }
            }
            float mw = BtnW("反転"), uw = BtnW(vMuted ? "音なし" : "音あり");
            var nr = new Rect(f.x, f.y, Mathf.Max(1, r.xMax - 6 - f.x - mw - uw - 10), BTN_H);
            Label(nr, vName, Css.dim, new GUIStyle(sText) { clipping = TextClipping.Clip });
            GUI.Label(nr, new GUIContent("", vName), GUIStyle.none);
            if (Button(new Rect(nr.xMax + 5, f.y, mw, BTN_H), "反転", vMirror, false, "左右反転") && modal == null) { vMirror = !vMirror; SaveVideoPrefs(); }
            if (Button(new Rect(nr.xMax + 5 + mw + 5, f.y, uw, BTN_H), vMuted ? "音なし" : "音あり") && modal == null) { vMuted = !vMuted; SaveVideoPrefs(); if (HasVideo) vp.SetDirectAudioMute(0, vMuted); }
            y += BTN_H + 8;

            float barsH = vid ? 2 * (BTN_H + 8) : 0;
            var box = new Rect(r.x + 1, y, r.width - 1, Mathf.Max(1, r.yMax - y - barsH));
            if (e.type == EventType.Repaint)
            {
                Fill(box, Color.black);
                Texture tex = vImage != null ? (Texture)vImage : HasVideo ? vp.texture : null;
                if (tex != null)
                {
                    float a = (float)tex.width / Mathf.Max(1, tex.height);
                    float w = box.width, h = w / a;
                    if (h > box.height) { h = box.height; w = h * a; }
                    var tr = new Rect(box.x + (box.width - w) / 2, box.y + (box.height - h) / 2, w, h);
                    GUI.DrawTextureWithTexCoords(tr, tex, vMirror ? new Rect(1, 0, -1, 1) : new Rect(0, 0, 1, 1));
                }
                if (vPath == null) Label(box, "動画か画像をここに置く", Css.dim, sCenter);
            }
            // 置く
            if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && box.Contains(e.mousePosition))
            {
                var fp = DragAndDrop.paths.FirstOrDefault(p => System.Text.RegularExpressions.Regex.IsMatch(p, "\\.(mp4|webm|mov|mkv|avi|m4v|png|jpe?g|webp|bmp|tga)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if (fp != null)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (e.type == EventType.DragPerform) { DragAndDrop.AcceptDrag(); OpenVideo(Path.GetFullPath(fp)); }
                    e.Use();
                }
            }
            if (!vid) return;
            y = box.yMax + 4;
            bool hv = HasVideo;
            f = new Flow(r.x + 6, y, r.xMax - 6);
            if (Button(f.Next(BtnW("-1")), "-1", false, !hv, "動画を1フレーム前へずらす") && modal == null) Nudge(-1);
            double t = hv ? VideoTimeOf(pg.S.frame) : 0;
            string mmss(double x) => $"{Math.Floor(x / 60)}:{(x % 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture)}";
            string tt = hv ? $"{mmss(Math.Max(0, t))} = {pg.S.frame}F" : "";
            float fw = BtnW("+1"), tw = TextW(tt);
            var sr = new Rect(f.x, f.y + 3, Mathf.Max(20, r.xMax - 6 - f.x - fw - tw - 10), BTN_H - 6);
            EditorGUI.BeginDisabledGroup(!hv);
            float ns = GUI.HorizontalSlider(sr, (float)t, 0, (float)Math.Max(0.001, VDuration));
            EditorGUI.EndDisabledGroup();
            GUI.Label(sr, new GUIContent("", "今のフレームに合わせる動画の位置"), GUIStyle.none);
            if (hv && Math.Abs(ns - t) > 1e-6) { vOffset = ns - pg.S.frame / pg.D.fps; SeekVideo(ns); }
            if (Button(new Rect(sr.xMax + 5, f.y, fw, BTN_H), "+1", false, !hv, "動画を1フレーム後ろへずらす") && modal == null) Nudge(1);
            Label(new Rect(sr.xMax + 5 + fw + 5, f.y, tw, BTN_H), tt, Css.text);
            y += BTN_H + 8;
            f = new Flow(r.x + 6, y, r.xMax - 6);
            Label(f.Next(TextW("0Fの位置")), "0Fの位置", Css.text);
            double no = Num(f.Next(64), Math.Round(vOffset * 1000) / 1000, !hv, "0フレームのときの動画の時刻（秒）");
            if (hv && Math.Abs(no - Math.Round(vOffset * 1000) / 1000) > 1e-9) { vOffset = double.IsNaN(no) ? 0 : no; VideoFollow(true); }
            Label(f.Next(TextW("秒")), "秒", Css.text);
            if (Button(f.Next(BtnW("ここを0F")), "ここを0F", false, !hv, "今の動画の位置を0フレームにする") && modal == null) { vOffset = vp.time; pg.goFrame(0); VideoFollow(true); }
        }
        void Nudge(int dir) { vOffset += dir / pg.D.fps; VideoFollow(true); }

        // ---------- 補正の床の印: 緑の輪 = 着いている足、緑の線 = 足の範囲、点 = 重心（範囲の外なら赤） ----------

        void NatMarks()
        {
            var nm = pg.updateNatMarks();
            if (nm == null) return;
            var cam = pg.camera;
            bool vis(V3 p) { var s = p.Clone().Project(cam); return s.z <= 1 && s.z >= -1; }
            Vector3 sc(V3 p) { var s = pg.screenOf(p); return new Vector3((float)s.x, (float)s.y, 0); }
            void Disc(V3 c, double r0, double r1, Color col)
            {
                Handles.color = col;
                const int N = 28;
                for (int k = 0; k < N; k++)
                {
                    double a0 = 2 * Math.PI * k / N, a1 = 2 * Math.PI * (k + 1) / N;
                    V3 P(double rr, double a) => new V3(c.x + rr * Math.Cos(a), c.y, c.z - rr * Math.Sin(a));
                    var o0 = P(r1, a0); var o1 = P(r1, a1);
                    if (!vis(o0) || !vis(o1)) continue;
                    if (r0 <= 0) { if (vis(c)) Handles.DrawAAConvexPolygon(sc(c), sc(o0), sc(o1)); continue; }
                    var i0 = P(r0, a0); var i1 = P(r0, a1);
                    if (!vis(i0) || !vis(i1)) continue;
                    Handles.DrawAAConvexPolygon(sc(i0), sc(o0), sc(o1), sc(i1));
                }
            }
            var green = Css.C("#5fbf6a"); green.a = 0.85f;
            foreach (var (p, r) in nm.rings) Disc(p, 0.8 * r, r, green);
            if (nm.poly != null && nm.poly.All(vis))
            {
                Handles.color = Css.C("#a8f0b0");
                var pts = nm.poly.Select(sc).ToList(); pts.Add(pts[0]);
                Handles.DrawPolyLine(pts.ToArray());
            }
            if (nm.dot != null)
            {
                var dc = Css.C(nm.dotColor); dc.a = 0.85f;
                Disc(nm.dot, 0, nm.dotR, dc);
            }
        }
    }
}
