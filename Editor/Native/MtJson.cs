using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MotionTool.Native
{
    /// <summary>
    /// JSON.parse / JSON.stringify と同じ形。オブジェクトはキーの順を持つ JObj、配列は List&lt;object&gt;、数は double。
    /// 数の書き方も JS と同じ（最短で戻る桁数、指数は 1e-7 の形）。ページが書いた物と同じ文字になるように。
    /// </summary>
    public sealed class JObj : IEnumerable<KeyValuePair<string, object>>
    {
        readonly List<string> keys = new List<string>();
        readonly Dictionary<string, object> map = new Dictionary<string, object>();
        public object this[string k]
        {
            get => map.TryGetValue(k, out var v) ? v : null;
            set { if (!map.ContainsKey(k)) keys.Add(k); map[k] = value; }
        }
        public bool Has(string k) => map.ContainsKey(k);
        public void Remove(string k) { if (map.Remove(k)) keys.Remove(k); }
        public IEnumerable<string> Keys
        {
            get
            {
                // JS と同じ: 整数のキーが先（小さい順）
                var ints = new List<KeyValuePair<uint, string>>(); var rest = new List<string>();
                foreach (var k in keys) { if (JsObj.IsIndex(k, out uint v)) ints.Add(new KeyValuePair<uint, string>(v, k)); else rest.Add(k); }
                ints.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var kv in ints) yield return kv.Value;
                foreach (var k in rest) yield return k;
            }
        }
        public int Count => keys.Count;
        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() { foreach (var k in Keys) yield return new KeyValuePair<string, object>(k, map[k]); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public string Str(string k) => this[k] as string;
        public double Num(string k, double def = double.NaN) => this[k] is double d ? d : def;
        public List<object> Arr(string k) => this[k] as List<object>;
        public JObj Obj(string k) => this[k] as JObj;
        public JObj Clone()
        {
            var o = new JObj();
            foreach (var kv in this) o[kv.Key] = MtJson.DeepClone(kv.Value);
            return o;
        }
    }

    public static class MtJson
    {
        public static object DeepClone(object v)
        {
            if (v is JObj o) return o.Clone();
            if (v is List<object> l) { var r = new List<object>(l.Count); foreach (var x in l) r.Add(DeepClone(x)); return r; }
            return v;
        }

        public static object Parse(string s)
        {
            int i = 0;
            Ws(s, ref i);
            var v = Value(s, ref i);
            Ws(s, ref i);
            if (i != s.Length) throw new FormatException("JSON: 余分な文字 " + i);
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r' || s[i] == '\uFEFF')) i++; }

        static object Value(string s, ref int i)
        {
            if (i >= s.Length) throw new FormatException("JSON: 途中で終わっている");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var o = new JObj();
                Ws(s, ref i);
                if (s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    if (s[i] != ':') throw new FormatException("JSON: : が無い " + i);
                    i++;
                    Ws(s, ref i);
                    o[k] = Value(s, ref i);
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return o; }
                    throw new FormatException("JSON: , か } が無い " + i);
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    Ws(s, ref i);
                    l.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("JSON: , か ] が無い " + i);
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            if (s[i] == '-') i++;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || s[i] == '+' || s[i] == '-')) i++;
            return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("JSON: 文字列が無い " + i);
            i++;
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: throw new FormatException("JSON: 知らないエスケープ");
                }
            }
            return sb.ToString();
        }

        public static string Stringify(object v)
        {
            var sb = new StringBuilder();
            Write(sb, v);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: Quote(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case double d: sb.Append(Num(d)); return;
                case float f: sb.Append(Num(f)); return;
                case int n: sb.Append(Num(n)); return;
                case long n: sb.Append(Num(n)); return;
                case JObj o:
                {
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in o)
                    {
                        if (kv.Value is Undefined) continue;
                        if (!first) sb.Append(',');
                        first = false;
                        Quote(sb, kv.Key);
                        sb.Append(':');
                        Write(sb, kv.Value);
                    }
                    sb.Append('}');
                    return;
                }
                case System.Collections.IEnumerable e:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var x in e)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Write(sb, x is Undefined ? null : x);
                    }
                    sb.Append(']');
                    return;
                }
                default: Quote(sb, v.ToString()); return;
            }
        }

        /// <summary>JSON.stringify で飛ばされる値（undefined）</summary>
        public sealed class Undefined { public static readonly Undefined Value = new Undefined(); }

        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || (c >= 0xD800 && c <= 0xDFFF && false)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        /// <summary>JS の Number#toString（最短で同じ値に戻る桁数）。</summary>
        public static string Num(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
            if (d == 0) return "0";
            // 正確な 10 進の値から、同じ値に戻るいちばん短い桁数（同じ桁数なら値にいちばん近い物）を取る
            bool neg0 = d < 0;
            string digits; int pointExp;
            ExactDigits(Math.Abs(d), out digits, out pointExp);
            string r = null;
            for (int p = 1; p <= 17; p++)
            {
                RoundDigits(digits, pointExp, p, out string md, out int e10);
                string t = (neg0 ? "-" : "") + md.Substring(0, 1) + (md.Length > 1 ? "." + md.Substring(1) : "") + "E" + (e10 >= 0 ? "+" : "-") + Math.Abs(e10).ToString(CultureInfo.InvariantCulture);
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double back)) continue;
                if (back == d) { r = t; break; }
            }
            // r = "-d.dddE+xxx"
            bool neg = r[0] == '-';
            if (neg) r = r.Substring(1);
            int ePos = r.IndexOf('E');
            string mant = r.Substring(0, ePos).Replace(".", "");
            int exp = int.Parse(r.Substring(ePos + 1), CultureInfo.InvariantCulture);
            mant = mant.TrimEnd('0');
            if (mant.Length == 0) mant = "0";
            int k = mant.Length, n = exp + 1;
            string o;
            if (k <= n && n <= 21) o = mant + new string('0', n - k);
            else if (0 < n && n <= 21) o = mant.Substring(0, n) + "." + mant.Substring(n);
            else if (-6 < n && n <= 0) o = "0." + new string('0', -n) + mant;
            else
            {
                int e = n - 1;
                string es = (e >= 0 ? "+" : "-") + Math.Abs(e);
                o = k == 1 ? mant + "e" + es : mant.Substring(0, 1) + "." + mant.Substring(1) + "e" + es;
            }
            return neg ? "-" + o : o;
        }

        /// <summary>d（正）の正確な 10 進の数字の並びと、先頭の桁の指数（d = 0.digits × 10^(pointExp+1)…の形で、先頭が 10^pointExp の桁）</summary>
        static void ExactDigits(double d, out string digits, out int pointExp)
        {
            long bits = BitConverter.DoubleToInt64Bits(d);
            int exp = (int)((bits >> 52) & 0x7FF);
            long man = bits & 0xFFFFFFFFFFFFFL;
            if (exp == 0) exp = 1; else man |= 1L << 52;
            exp -= 1075;
            System.Numerics.BigInteger num = man, den = 1;
            if (exp > 0) num <<= exp; else den <<= -exp;
            // num/den を 10 進で。整数部と小数部
            var ip = System.Numerics.BigInteger.DivRem(num, den, out var rem);
            string ints = ip.IsZero ? "" : ip.ToString(CultureInfo.InvariantCulture);
            var sb = new StringBuilder(ints);
            int lead = ints.Length; // 小数点より前の桁数
            int zeros = 0;
            bool started = ints.Length > 0;
            int guard = 0;
            while (!rem.IsZero && guard++ < 1200)
            {
                rem *= 10;
                var dg = System.Numerics.BigInteger.DivRem(rem, den, out rem);
                if (!started && dg.IsZero) { zeros++; continue; }
                started = true;
                sb.Append((char)('0' + (int)dg));
            }
            digits = sb.ToString();
            pointExp = ints.Length > 0 ? lead - 1 : -(zeros + 1);
        }

        static void RoundDigits(string digits, int pointExp, int p, out string md, out int e10)
        {
            if (digits.Length <= p) { md = digits.TrimEnd('0'); if (md.Length == 0) md = "0"; e10 = pointExp; return; }
            var head = digits.Substring(0, p).ToCharArray();
            bool up = digits[p] > '5' || (digits[p] == '5' && (digits.Substring(p + 1).TrimEnd('0').Length > 0 || ((head[p - 1] - '0') % 2 == 1)));
            e10 = pointExp;
            if (up)
            {
                int k = p - 1;
                while (k >= 0) { if (head[k] == '9') { head[k] = '0'; k--; } else { head[k]++; break; } }
                if (k < 0) { md = "1" + new string(head); md = md.Substring(0, p); e10++; }
                else md = new string(head);
            }
            else md = new string(head);
            md = md.TrimEnd('0');
            if (md.Length == 0) md = "0";
        }

        // ---- 読むときの手伝い ----
        public static double D(object o, double def = double.NaN) => o is double d ? d : o is bool b ? (b ? 1 : 0) : def;
        public static double[] Doubles(object o)
        {
            if (!(o is List<object> l)) return null;
            var r = new double[l.Count];
            for (int i = 0; i < l.Count; i++) r[i] = D(l[i], double.NaN);
            return r;
        }
        public static List<object> L(params object[] items) => new List<object>(items);
        public static List<object> Nums(IEnumerable<double> v) { var l = new List<object>(); foreach (var x in v) l.Add(x); return l; }
        /// <summary>JS の真偽（0・NaN・空文字・null・false は偽）</summary>
        public static bool Truthy(object o) => o switch
        {
            null => false,
            bool b => b,
            double d => d != 0 && !double.IsNaN(d),
            string s => s.Length > 0,
            _ => true,
        };
    }
}
