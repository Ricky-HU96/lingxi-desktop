using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    // 每张卡片只在自己的范围内覆盖颜色。动态增加的待办、搜索结果和对话也会自动取到这一层资源。
    internal static class WidgetPalette
    {
        static readonly object InsetKey=new object(), EdgeKey=new object(), ChosenKey=new object(),
            ButtonKey=new object(), FieldKey=new object();
        static readonly Dictionary<string,object> TextKeys=new Dictionary<string,object>();
        static readonly ResourceDictionary NightWindow=new ResourceDictionary();
        static readonly ResourceDictionary Plain=new ResourceDictionary(), Dark=new ResourceDictionary(),
            Glass=new ResourceDictionary(), Warm=new ResourceDictionary();

        static WidgetPalette()
        {
            TextColor(View.Ink,"#F5FAFF","#0C2338");
            TextColor(View.Muted,"#D5E4F3","#243D54");
            TextColor(View.Blue,"#ADE0FF","#074778");
            TextColor("#9C5217","#FFD29A","#753506");
            TextColor("#BC2537","#FF989F","#A9132A");
            TextColor("#AB4805","#FFB563","#953D00");
            string[] bright={"#9FD5FF","#87E5D2","#E3C2FF","#FFCB9F","#FFB8D9","#C5DDF4"};
            string[] deep={"#074778","#084F48","#532879","#793B1C","#792741","#283F55"};
            for (int i=0;i<View.Colors.Length;i++) TextColor(View.Colors[i],bright[i],deep[i]);
            Layers(Plain,"#ABFFFFFF","#CBDBEB","#CFE6FD","#FFFFFF","#FFFFFF");
            Layers(Dark,"#55081021","#547493B5","#315E86","#344F6D","#730B1727");
            NightWindow.MergedDictionaries.Add(Dark);
            Layers(NightWindow,"#303030","#28FFFFFF","#435A70","#393939","#353535");
            NightWindow[TextKeys[View.Muted]]=View.Brush("#C5C6CA");
            Layers(Glass,"#34F5FBFF","#7097B0C4","#7698C8EB","#69F6FBFF","#46F7FBFF");
            Layers(Warm,"#6AFFF3DD","#D9CBB7","#F7DDBB","#FFFCF6","#FFFCF6");
            Plain[GlassSurface.ShadowKey]=GlassSurface.Light;
            Glass[GlassSurface.ShadowKey]=GlassSurface.Light;
            Dark[GlassSurface.ShadowKey]=GlassSurface.Dark;
            if (Application.Current!=null) Application.Current.Resources.MergedDictionaries.Add(Plain);
        }

        static void TextColor(string standard,string night,string glass)
        {
            var key=new object();
            TextKeys.Add(standard,key);
            Plain[key]=View.Brush(standard);
            Dark[key]=View.Brush(night);
            Glass[key]=View.Brush(glass);
        }

        static void Layers(ResourceDictionary resources,string inset,string edge,string active,string button,string field)
        {
            resources[InsetKey]=View.Brush(inset);
            resources[EdgeKey]=View.Brush(edge);
            resources[ChosenKey]=View.Brush(active);
            resources[ButtonKey]=View.Brush(button);
            resources[FieldKey]=View.Brush(field);
        }

        internal static void Shell(FrameworkElement root)
        {
            var layers=root.Resources.MergedDictionaries;
            layers.Remove(Plain);
            layers.Remove(NightWindow);
            layers.Add(RuntimeOptions.Dark ? NightWindow : Plain);
        }

        internal static void LightPopup(FrameworkElement panel)
        {
            panel.Resources.MergedDictionaries.Add(Plain);
        }

        internal static void ClearBackgrounds(FrameworkElement card)
        {
            card.Resources[FieldKey]=Brushes.Transparent;
            card.Resources[InsetKey]=Brushes.Transparent;
            card.Resources[ButtonKey]=Brushes.Transparent;
        }

        internal static void Install(FrameworkElement card,Appearance theme)
        {
            if (!theme.Dark && !theme.Glass) card.Resources.MergedDictionaries.Add(Plain);
            if (theme.Dark) card.Resources.MergedDictionaries.Add(Dark);
            if (theme.Glass) card.Resources.MergedDictionaries.Add(Glass);
            if (theme.Id=="linen") card.Resources.MergedDictionaries.Add(Warm);
        }

        internal static void Contrast(FrameworkElement card,Appearance theme,double opacity,double brightness,string mode)
        {
            if (opacity>.55) return;
            // 估算透过面板后的亮度。更换卡片自己的颜色资源，不重建正在编辑的内容。
            double cover=theme.Glass ? GlassSurface.Cover(opacity) : opacity;
            double tone=(theme.Dark ? 46 : 244)*cover+brightness*(1-cover);
            bool light=mode=="light" || (mode!="dark" && tone<132);
            var palette=light ? Dark : Glass;
            var layers=card.Resources.MergedDictionaries;
            if (layers.Count==1 && layers[0]==palette) return;
            layers.Clear();
            layers.Add(palette);
        }

        static void Use(FrameworkElement target,DependencyProperty property,object key)
        {
            if (Application.Current==null) target.SetValue(property,Plain[key]);
            else target.SetResourceReference(property,key);
        }

        internal static void Ink(TextBlock text,string color)
        {
            object key;
            if (TextKeys.TryGetValue(color,out key)) Use(text,TextBlock.ForegroundProperty,key);
            else text.Foreground=View.Brush(color);
        }

        internal static void FieldInk(Control field) { Use(field,Control.ForegroundProperty,TextKeys[View.Ink]); }
        internal static void Edit(TextBox field)
        {
            Use(field,Control.ForegroundProperty,TextKeys[View.Ink]);
            Use(field,TextBox.CaretBrushProperty,TextKeys[View.Blue]);
            Use(field,Control.BorderBrushProperty,EdgeKey);
            if (field.Background!=Brushes.Transparent) Use(field,Control.BackgroundProperty,FieldKey);
        }

        internal static void Inset(Border area,bool highlighted=false)
        {
            Use(area,Border.BackgroundProperty,highlighted ? ChosenKey : InsetKey);
            Use(area,Border.BorderBrushProperty,EdgeKey);
        }

        internal static void ButtonFace(Button button,bool inset=false)
        {
            Use(button,Control.BackgroundProperty,inset ? InsetKey : ButtonKey);
            Use(button,Control.BorderBrushProperty,EdgeKey);
        }

        internal static void Choose(Button button,bool selected)
        {
            if (selected) Use(button,Control.BackgroundProperty,ChosenKey);
            else button.Background=Brushes.Transparent;
        }
    }
}
