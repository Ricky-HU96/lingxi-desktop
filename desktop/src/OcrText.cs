using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace LingxiDesk
{
    // 独立安装时不启动灵犀服务。此处对应 app/extract.py 的 clean_text 及其三项辅助规则。
    internal static class OcrText
    {
        static readonly Regex Ignored = new Regex(@"[\x00-\x08\x0b\x0c\x0e-\x1f\x7f\u200b-\u200f\u202a-\u202e\u2060\ufeff]");
        static readonly Regex Percent = new Regex(@"%[0-9a-fA-F]{2}");
        static readonly Regex HanSpaces = new Regex(@"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])");

        static string Repair(string text)
        {
            var valid = new StringBuilder(text.Length);
            bool missing = false;
            for (int i=0;i<text.Length;i++)
            {
                if (Char.IsSurrogatePair(text,i)) { valid.Append(text,i,2); i++; continue; }
                if (Char.IsSurrogate(text[i])) { missing = true; continue; }
                valid.Append(text[i]);
            }
            if (missing) valid.Replace("\uFFFD","");
            return valid.ToString();
        }

        static bool Noise(string line)
        {
            int length=0, dots=0, percent=0, amps=0, good=0;
            bool chinese=false;
            for (int i=0;i<line.Length;i++)
            {
                char ch=line[i];
                if (ch=='.' || ch=='·' || ch=='。') dots++;
                if (ch=='%') percent++;
                if (ch=='&') amps++;
                bool han = ch>='\u4e00' && ch<='\u9fff';
                if (han) chinese = true;
                if (han || Char.IsLetter(line,i) || Char.IsNumber(line,i) ||
                    " ，。、；：！？（）《》-—·.,:;!?()[]".IndexOf(ch)>=0) good++;
                if (Char.IsSurrogatePair(line,i)) i++;
                length++;
            }
            if (dots>=6 && dots*2>length && !line.Contains("…")) return true;
            if (length<=40) return false;
            return (percent>=3 && Percent.IsMatch(line)) || (amps>=3 && line.Contains("=") && !chinese)
                || good*10 < length*3;
        }

        internal static string CleanText(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return "";
            string body = Repair(Ignored.Replace(raw,"")).Replace("\r\n","\n").Replace('\r','\n');
            var lines=new List<string>();
            bool blank=false;
            foreach (string row in body.Split('\n'))
            {
                string s=row.Trim();
                if (s.Length==0) { blank = lines.Count>0; continue; }
                if (Noise(s)) continue;
                if (blank) lines.Add("");
                blank=false;
                lines.Add(s);
            }
            return String.Join("\n",lines);
        }

        // 系统识别器逐字分隔汉字。先执行完整清洗，再合并汉字间的空格，保留英文词间空格。
        internal static string Display(string raw)
        {
            return HanSpaces.Replace(CleanText(raw),"").Replace("\n",Environment.NewLine);
        }
    }
}
