using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Beamline
{
    // Same console palette as the Windows build: black background, grey tiles, dark red for "selected".
    static class Pal
    {
        public static readonly Color Bg = Color.FromRgb(0, 0, 0);
        public static readonly Color Panel = Color.FromRgb(8, 8, 9);
        public static readonly Color Button = Color.FromRgb(40, 40, 42);
        public static readonly Color Input = Color.FromRgb(22, 22, 24);
        public static readonly Color Border = Color.FromRgb(62, 62, 66);
        public static readonly Color Text = Color.FromRgb(235, 235, 235);
        public static readonly Color Dim = Color.FromRgb(150, 150, 150);
        public static readonly Color Accent = Color.FromRgb(128, 26, 26);
        public static readonly Color Tile = Color.FromRgb(38, 38, 40);
        public static readonly Color Go = Color.FromRgb(30, 140, 70);
        public static readonly Color Danger = Color.FromRgb(200, 40, 40);
        public static readonly Color SelRed = Color.FromRgb(220, 50, 50);
        public static readonly Color ProgRed = Color.FromRgb(255, 95, 95);
        public static readonly Color Warn = Color.FromRgb(255, 170, 60);

        public static IBrush B(Color c) { return new SolidColorBrush(c); }
        public static IBrush B(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)); }
        public static Color FromArgb(int argb) { return Color.FromArgb(255, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb); }
        public static int ToArgb(Color c) { return unchecked((int)0xFF000000) | (c.R << 16) | (c.G << 8) | c.B; }

        public static readonly Typeface Face = new Typeface(FontFamily.Default);
        public static readonly Typeface FaceBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

        public static FormattedText Text_(string s, double size, IBrush brush, bool bold = false)
        {
            return new FormattedText(s ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? FaceBold : Face, size, brush);
        }

        // draw text centred (or left-aligned) in a box, with ellipsis
        public static void DrawText(DrawingContext ctx, string s, double size, IBrush brush, Rect box, TextAlignment align = TextAlignment.Center,
                                    bool wrap = false, bool vcenter = true, bool bold = false)
        {
            var ft = Text_(s, size, brush, bold);
            ft.MaxTextWidth = Math.Max(1, box.Width);
            ft.TextAlignment = align;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            if (wrap) ft.MaxTextHeight = Math.Max(1, box.Height); else ft.MaxLineCount = 1;
            double y = vcenter ? box.Y + (box.Height - ft.Height) / 2 : box.Y;
            ctx.DrawText(ft, new Point(box.X, y));
        }

        // control styles so stock Avalonia controls match the console look
        public static Styles MakeStyles()
        {
            var st = new Styles();
            st.Add(new Style(x => x.OfType<Button>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, B(Button)),
                    new Setter(TemplatedControl.ForegroundProperty, B(Text)),
                    new Setter(TemplatedControl.BorderBrushProperty, B(Border)),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 4)),
                    new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 4, 4)),
                    new Setter(TemplatedControl.FontSizeProperty, 12.0),
                }
            });
            foreach (var t in new[] { typeof(TextBox), typeof(ComboBox), typeof(NumericUpDown) })
            {
                var type = t;
                st.Add(new Style(x => x.OfType(type))
                {
                    Setters =
                    {
                        new Setter(TemplatedControl.BackgroundProperty, B(Input)),
                        new Setter(TemplatedControl.BorderBrushProperty, B(Border)),
                        new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)),
                        new Setter(TemplatedControl.FontSizeProperty, 12.0),
                        new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 4, 4)),
                    }
                });
            }
            st.Add(new Style(x => x.OfType<TextBlock>()) { Setters = { new Setter(TextBlock.FontSizeProperty, 12.0) } });
            return st;
        }
    }

    // small factory helpers, like the Windows build's Btn/Lbl/Hint
    static class Ui
    {
        public static Button Btn(string text, Action click)
        {
            var b = new Button { Content = text };
            if (click != null) b.Click += (s, e) => click();
            return b;
        }

        public static TextBlock Lbl(string t, IBrush fg = null)
        {
            return new TextBlock { Text = t, Foreground = fg ?? Pal.B(Pal.Text), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
        }

        public static TextBlock Header(string t)
        {
            return new TextBlock { Text = t, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Pal.B(Pal.Text), Margin = new Thickness(0, 12, 0, 6) };
        }

        public static TextBlock Hint(string t, double maxWidth = 470)
        {
            return new TextBlock { Text = t, Foreground = Pal.B(Pal.Dim), TextWrapping = TextWrapping.Wrap, MaxWidth = maxWidth,
                                   HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 6) };
        }

        public static StackPanel Row(params Control[] cs)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            foreach (var c in cs) p.Children.Add(c);
            return p;
        }

        public static StackPanel Col(params Control[] cs)
        {
            var p = new StackPanel { Orientation = Orientation.Vertical };
            foreach (var c in cs) p.Children.Add(c);
            return p;
        }

        public static Slider Slider(double min, double max, double width = 220)
        {
            return new Slider { Minimum = min, Maximum = max, Width = width, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -6, 8, -6) };
        }

        public static ComboBox Combo(IEnumerable<string> items, double width = 220)
        {
            var c = new ComboBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var i in items) c.Items.Add(i);
            return c;
        }

        public static TextBox Txt(double width)
        {
            return new TextBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        }

        public static NumericUpDown Num(decimal min, decimal max, double width, decimal value = 0, int decimals = 0)
        {
            return new NumericUpDown
            {
                Minimum = min, Maximum = max, Width = Math.Max(width, 130), Value = Math.Max(min, Math.Min(max, value)),
                HorizontalAlignment = HorizontalAlignment.Left,
                Increment = decimals > 0 ? 0.1m : 1, FormatString = decimals > 0 ? "0.0" : "0", ShowButtonSpinner = true,
            };
        }

        public static CheckBox Check(string t, bool on = false)
        {
            return new CheckBox { Content = t, IsChecked = on, Foreground = Pal.B(Pal.Text), Margin = new Thickness(0, 0, 10, 2) };
        }

        // two-column label / control table
        public static Grid Form() { return new Grid { ColumnDefinitions = new ColumnDefinitions("120,*") }; }

        public static void AddRow(Grid g, string label, Control c, List<Control> track = null)
        {
            int r = g.RowDefinitions.Count;
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = Lbl(label, Pal.B(Pal.Dim));
            Grid.SetRow(l, r); Grid.SetColumn(l, 0);
            Grid.SetRow(c, r); Grid.SetColumn(c, 1);
            g.Children.Add(l); g.Children.Add(c);
            if (track != null) { track.Add(l); track.Add(c); }
        }

        public static double D(decimal? v) { return v.HasValue ? (double)v.Value : 0; }
        public static int I(decimal? v) { return v.HasValue ? (int)v.Value : 0; }
    }
}
