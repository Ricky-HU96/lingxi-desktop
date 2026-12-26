using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace LingxiDesk
{
    public sealed class ParcelItem
    {
        public string Number = "", Carrier = "", Note = "";
        public bool Archived;
        internal ParcelItem Copy() { return (ParcelItem)MemberwiseClone(); }

        // 只按固定清单打开官网。布局只保存快递公司名称，不保存地址，地址也不拼接单号。
        internal static readonly Dictionary<string,string> Sites = new Dictionary<string,string> {
            {"顺丰速运","https://www.sf-express.com/chn/sc/waybill"},
            {"京东物流","https://www.jdl.com/"},
            {"中通快递","https://www.zto.com/check"},
            {"圆通速递","https://www.yto.net.cn/ytoExpress/waybill/search/"},
            {"申通快递","https://www.sto.cn/"},
            {"韵达速递","https://web.yundaex.com/infoInquiry?cid=0&nav_id=262"},
            {"极兔速递","https://www.jtexpress.cn/"},
            {"德邦快递","https://www.deppon.com/track/ordertrack"},
            {"中国邮政","https://nmc.ems.com.cn/imcloud/static/lead.html"}
        };

        internal string Company { get { return Sites.ContainsKey(Carrier ?? "") ? Carrier : "未选公司"; } }
        internal string Tail { get { return "尾号 "+Number.Substring(Number.Length-4); } }
        internal string Reminder { get { return "取快递 · "+(Company=="未选公司" ? "" : Company+" · ")+Tail; } }

        static bool IsValidNumber(string number)
        {
            return number!=null && number.Length>=6 && number.Length<=40 &&
                Regex.IsMatch(number,@"\A[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*\z") && number.Any(Char.IsDigit);
        }

        internal static void Validate(List<ParcelItem> items)
        {
            if (items==null) return;
            foreach (var item in items)
            {
                if (item==null || !IsValidNumber(item.Number)) throw new InvalidDataException("快递单号格式有误");
                if (item.Carrier==null) item.Carrier="";
                if (item.Note==null) item.Note="";
            }
        }

        internal static string Store(List<ParcelItem> items,ParcelItem current,string carrier,string number,string note)
        {
            number=(number ?? "").Trim();
            note=(note ?? "").Trim();
            if (!IsValidNumber(number)) return "单号需 6 至 40 位字母、数字或连字符";
            if (!String.IsNullOrEmpty(carrier) && !Sites.ContainsKey(carrier)) return "请重新选择快递公司";
            if (note.Length>40 || note.Any(Char.IsControl)) return "备注限 40 字，请勿换行";
            try { XmlConvert.VerifyXmlChars(note); }
            catch (XmlException) { return "请移除备注中的特殊字符"; }
            var same=items.FirstOrDefault(x=>x!=current &&
                String.Equals(x.Number,number,StringComparison.OrdinalIgnoreCase) &&
                (String.IsNullOrEmpty(x.Carrier) || String.IsNullOrEmpty(carrier) || carrier==x.Carrier));
            if (same!=null) return same.Archived ? "单号已归档，请在「已归档」中恢复" : "这张卡片已有该单号";
            if (current==null) { current=new ParcelItem(); items.Insert(0,current); }
            current.Number=number;
            current.Carrier=carrier ?? "";
            current.Note=note;
            return null;
        }

        // 复制与打开分开处理。单号只交给剪贴板，由本人在官网粘贴并按要求验证。
        internal string Lookup(Action<string> copy,Action<string> launch)
        {
            string target;
            if (!Sites.TryGetValue(Carrier ?? "",out target)) return "请先选择快递公司";
            if (!IsValidNumber(Number)) return "请先修改快递单号";
            try { copy(Number); }
            catch (Exception) { return "无法复制单号，请稍后再试"; }
            try { launch(target); }
            catch (Exception) { return "单号已复制，浏览器未能打开"; }
            return Carrier=="中国邮政" ? "单号已复制，请在官网点「查邮件」" : "单号已复制，请在官网粘贴查询";
        }
    }
}
