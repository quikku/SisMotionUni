using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace MotionTool.Native
{
    /// <summary>JS のオブジェクトのキーの順（整数のキーが小さい順に先、ほかは入れた順）を持つ辞書。FBXLoader の for…in の順をそろえるため。</summary>
    public sealed class JsObj
    {
        readonly Dictionary<string, object> map = new Dictionary<string, object>();
        readonly List<string> order = new List<string>();
        public bool Has(string k) => map.ContainsKey(k);
        public object Get(string k) => map.TryGetValue(k, out var v) ? v : null;
        public void Set(string k, object v)
        {
            if (!map.ContainsKey(k)) order.Add(k);
            map[k] = v;
        }
        public object this[string k] { get => Get(k); set => Set(k, value); }
        public JsObj Obj(string k) => Get(k) as JsObj;

        public static bool IsIndex(string s, out uint v)
        {
            v = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 10) return false;
            if (s.Length > 1 && s[0] == '0') return false;
            ulong acc = 0;
            foreach (char c in s) { if (c < '0' || c > '9') return false; acc = acc * 10 + (ulong)(c - '0'); }
            if (acc >= 4294967295UL) return false;
            v = (uint)acc;
            return true;
        }

        public List<string> Keys()
        {
            var ints = new List<KeyValuePair<uint, string>>();
            var rest = new List<string>();
            foreach (var k in order) { if (IsIndex(k, out uint v)) ints.Add(new KeyValuePair<uint, string>(v, k)); else rest.Add(k); }
            ints.Sort((a, b) => a.Key.CompareTo(b.Key));
            var outKeys = new List<string>(order.Count);
            foreach (var kv in ints) outKeys.Add(kv.Value);
            outKeys.AddRange(rest);
            return outKeys;
        }

        /// <summary>JS の Number → 文字列（整数の値だけ。FBX の ID 用）</summary>
        public static string NumKey(double d)
        {
            if (d == Math.Floor(d) && Math.Abs(d) < 1e21) return new BigInteger(d).ToString();
            return d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>FBXLoader r170 の BinaryParser をそのまま写したもの。返すのは FBXTree と同じ形の JsObj。</summary>
    public static class FbxReader
    {
        sealed class Reader
        {
            public readonly byte[] b; public int off;
            public Reader(byte[] b) { this.b = b; }
            public uint U32() { uint v = BitConverter.ToUInt32(b, off); off += 4; return v; }
            public int I32() { int v = BitConverter.ToInt32(b, off); off += 4; return v; }
            public double U64() { uint lo = U32(), hi = U32(); return hi * 4294967296.0 + lo; }
            public double I64()
            {
                uint low = U32(), high = U32();
                if ((high & 0x80000000) != 0)
                {
                    // JS の 32 ビットの演算のまま（~ と & は符号つき 32 ビットになる）
                    int h = ~(int)high & unchecked((int)0xFFFFFFFF);
                    int l = ~(int)low & unchecked((int)0xFFFFFFFF);
                    if (l == unchecked((int)0xFFFFFFFF) && false) h = (h + 1);
                    l = unchecked(l + 1);
                    return -(h * 4294967296.0 + l);
                }
                return high * 4294967296.0 + low;
            }
            public string Str(int size)
            {
                int start = off; off += size;
                int n = Array.IndexOf(b, (byte)0, start, size);
                int len = n >= 0 ? n - start : size;
                return Encoding.UTF8.GetString(b, start, len);
            }
        }

        public static bool IsBinary(byte[] bytes)
        {
            if (bytes.Length < 20) return false;
            return Encoding.ASCII.GetString(bytes, 0, 18) == "Kaydara FBX Binary";
        }

        public static JsObj Parse(byte[] buffer)
        {
            var r = new Reader(buffer);
            r.off = 23;
            uint version = r.U32();
            if (version < 6400) throw new Exception("FBX version not supported, FileVersion: " + version);
            var all = new JsObj();
            while (!EndOfContent(r))
            {
                var node = ParseNode(r, version);
                if (node != null) all.Set((string)node.Get("name") ?? "", node);
            }
            return all;
        }

        static bool EndOfContent(Reader r)
        {
            long size = r.b.Length;
            if (size % 16 == 0) return ((r.off + 160 + 16) & ~0xf) >= size;
            return r.off + 160 + 16 >= size;
        }

        static JsObj ParseNode(Reader r, uint version)
        {
            var node = new JsObj();
            double endOffset = version >= 7500 ? r.U64() : r.U32();
            double numProps = version >= 7500 ? r.U64() : r.U32();
            if (version >= 7500) r.U64(); else r.U32();
            int nameLen = r.b[r.off++];
            string name = r.Str(nameLen);
            if (endOffset == 0) return null;
            var props = new List<object>();
            for (int i = 0; i < numProps; i++) props.Add(ParseProperty(r));
            object id = props.Count > 0 ? props[0] : "";
            object attrName = props.Count > 1 ? props[1] : "";
            object attrType = props.Count > 2 ? props[2] : "";
            node.Set("singleProperty", numProps == 1 && r.off == endOffset);
            while (endOffset > r.off)
            {
                var sub = ParseNode(r, version);
                if (sub != null) ParseSubNode(name, node, sub);
            }
            node.Set("propertyList", props);
            if (id is double) node.Set("id", id);
            if (!(attrName is string s1 && s1 == "")) node.Set("attrName", attrName);
            if (!(attrType is string s2 && s2 == "")) node.Set("attrType", attrType);
            if (name != "") node.Set("name", name);
            return node;
        }

        static void ParseSubNode(string name, JsObj node, JsObj sub)
        {
            var props = (List<object>)sub.Get("propertyList");
            string subName = (string)sub.Get("name") ?? "";
            if (sub.Get("singleProperty") is bool sp && sp)
            {
                object value = props[0];
                if (value is Array)
                {
                    node.Set(subName, sub);
                    sub.Set("a", value);
                }
                else node.Set(subName, value);
            }
            else if (name == "Connections" && subName == "C")
            {
                var arr = new List<object>();
                for (int i = 1; i < props.Count; i++) arr.Add(props[i]);
                if (!(node.Get("connections") is List<List<object>> list)) { list = new List<List<object>>(); node.Set("connections", list); }
                list.Add(arr);
            }
            else if (subName == "Properties70")
            {
                foreach (var k in sub.Keys()) node.Set(k, sub.Get(k));
            }
            else if (name == "Properties70" && subName == "P")
            {
                string pn = props[0] as string ?? "";
                string t1 = props[1] as string ?? "";
                object t2 = props[2], flag = props[3];
                if (pn.StartsWith("Lcl ")) pn = "Lcl_" + pn.Substring(4);
                if (t1.StartsWith("Lcl ")) t1 = "Lcl_" + t1.Substring(4);
                object value;
                if (t1 == "Color" || t1 == "ColorRGB" || t1 == "Vector" || t1 == "Vector3D" || t1.StartsWith("Lcl_"))
                    value = new object[] { At(props, 4), At(props, 5), At(props, 6) };
                else value = At(props, 4);
                var p = new JsObj();
                p.Set("type", t1); p.Set("type2", t2); p.Set("flag", flag); p.Set("value", value);
                node.Set(pn, p);
            }
            else if (!node.Has(subName))
            {
                if (sub.Get("id") is double id)
                {
                    var o = new JsObj();
                    o.Set(JsObj.NumKey(id), sub);
                    node.Set(subName, o);
                }
                else node.Set(subName, sub);
            }
            else
            {
                if (subName == "PoseNode")
                {
                    if (!(node.Get(subName) is List<object> l)) { l = new List<object> { node.Get(subName) }; node.Set(subName, l); }
                    l.Add(sub);
                }
                else if (node.Get(subName) is JsObj holder)
                {
                    // JS は node[name][undefined] にも入れる（キー "undefined"）
                    string key = sub.Get("id") is double id ? JsObj.NumKey(id) : "undefined";
                    if (!holder.Has(key)) holder.Set(key, sub);
                }
            }
        }

        static object At(List<object> l, int i) => i < l.Count ? l[i] : null;

        static object ParseProperty(Reader r)
        {
            char type = (char)r.b[r.off++];
            switch (type)
            {
                case 'C': return r.b[r.off++] == 1;
                case 'D': { double v = BitConverter.ToDouble(r.b, r.off); r.off += 8; return v; }
                case 'F': { double v = BitConverter.ToSingle(r.b, r.off); r.off += 4; return v; }
                case 'I': return (double)r.I32();
                case 'L': return r.I64();
                case 'R': { int len = (int)r.U32(); var a = new byte[len]; Buffer.BlockCopy(r.b, r.off, a, 0, len); r.off += len; return a; }
                case 'S': { int len = (int)r.U32(); return r.Str(len); }
                case 'Y': { double v = BitConverter.ToInt16(r.b, r.off); r.off += 2; return v; }
                case 'b': case 'c': case 'd': case 'f': case 'i': case 'l':
                {
                    int n = (int)r.U32();
                    uint enc = r.U32();
                    int clen = (int)r.U32();
                    Reader src;
                    if (enc == 0) src = r;
                    else
                    {
                        var raw = new byte[clen];
                        Buffer.BlockCopy(r.b, r.off, raw, 0, clen);
                        r.off += clen;
                        src = new Reader(Inflate(raw));
                    }
                    switch (type)
                    {
                        case 'b': case 'c':
                        {
                            var a = new bool[n];
                            for (int i = 0; i < n; i++) a[i] = src.b[src.off++] == 1;
                            return a;
                        }
                        case 'd':
                        {
                            var a = new double[n];
                            for (int i = 0; i < n; i++) { a[i] = BitConverter.ToDouble(src.b, src.off); src.off += 8; }
                            return a;
                        }
                        case 'f':
                        {
                            var a = new double[n];
                            for (int i = 0; i < n; i++) { a[i] = BitConverter.ToSingle(src.b, src.off); src.off += 4; }
                            return a;
                        }
                        case 'i':
                        {
                            var a = new double[n];
                            for (int i = 0; i < n; i++) a[i] = src.I32();
                            return a;
                        }
                        default:
                        {
                            var a = new double[n];
                            for (int i = 0; i < n; i++) a[i] = src.I64();
                            return a;
                        }
                    }
                }
                default: throw new Exception("FBX: Unknown property type " + type);
            }
        }

        static byte[] Inflate(byte[] z)
        {
            using (var ms = new MemoryStream(z, 2, z.Length - 2))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var o = new MemoryStream())
            {
                ds.CopyTo(o);
                return o.ToArray();
            }
        }

        // ---- ページの readAxes / axisConversion ----

        public static Dictionary<string, int> ReadAxes(byte[] bytes)
        {
            string[] names = { "UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign", "CoordAxis", "CoordAxisSign" };
            var o = new Dictionary<string, int> { ["UpAxis"] = 1, ["UpAxisSign"] = 1, ["FrontAxis"] = 2, ["FrontAxisSign"] = 1, ["CoordAxis"] = 0, ["CoordAxisSign"] = 1 };
            if (IsBinary(bytes))
            {
                foreach (var name in names)
                {
                    var pat = new List<byte> { 83, (byte)name.Length, 0, 0, 0 };
                    foreach (char ch in name) pat.Add((byte)ch);
                    int found = -1;
                    for (int s = 0; s + pat.Count < bytes.Length; s++)
                    {
                        bool ok = true;
                        for (int k = 0; k < pat.Count; k++) if (bytes[s + k] != pat[k]) { ok = false; break; }
                        if (ok) { found = s; break; }
                    }
                    if (found < 0) continue;
                    int j = found + pat.Count;
                    for (int n = 0; n < 3 && bytes[j] == 83; n++) j += 5 + (int)BitConverter.ToUInt32(bytes, j + 1);
                    if (bytes[j] == 73) o[name] = BitConverter.ToInt32(bytes, j + 1);
                }
            }
            else
            {
                string text = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200000));
                foreach (var name in names)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(text, "\"" + name + "\"\\s*,\\s*\"int\"\\s*,\\s*\"Integer\"\\s*,\\s*\"\"\\s*,\\s*(-?\\d+)");
                    if (m.Success) o[name] = int.Parse(m.Groups[1].Value);
                }
            }
            return o;
        }

        public static M4 AxisConversion(Dictionary<string, int> a)
        {
            V3 Axis(int i, int s) => new V3(i == 0 ? s : 0, i == 1 ? s : 0, i == 2 ? s : 0);
            var c = Axis(a["CoordAxis"], a["CoordAxisSign"]);
            var u = Axis(a["UpAxis"], a["UpAxisSign"]);
            var f = Axis(a["FrontAxis"], a["FrontAxisSign"]);
            var m = new M4().MakeBasis(c, u, f);
            if (Math.Abs(m.Determinant() - 1) > 1e-6) return new M4();
            return m.Transpose();
        }
    }
}
