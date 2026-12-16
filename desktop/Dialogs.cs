using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Beamline
{
    // Small modal dialogs: a form with label/control rows and OK/Cancel, plus message, confirm, prompt and colour pickers.
    class FormDialog : Window
    {
        readonly Grid form = Ui.Form();
        readonly StackPanel body = new StackPanel { Margin = new Thickness(16) };
        bool ok;

        public FormDialog(string title, string okText = "OK", bool cancel = true)
        {
            Title = title;
            SizeToContent = SizeToContent.WidthAndHeight;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Pal.B(Pal.Panel);
            ShowInTaskbar = false;
            body.Children.Add(form);
            var okB = Ui.Btn(okText, () => { ok = true; Close(); });
            okB.IsDefault = true; okB.Background = Pal.B(Pal.Accent);
            var buttons = Ui.Row(okB);
            if (cancel) { var c = Ui.Btn("Cancel", () => Close()); c.IsCancel = true; buttons.Children.Add(c); }
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 14, 0, 0);
            body.Children.Add(buttons);
            Content = body;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
        }

        public void AddRow(string label, Control c) { Ui.AddRow(form, label, c); }
        public void AddBlock(Control c) { body.Children.Insert(body.Children.Count - 1, c); }

        public async Task<bool> Run(Window owner)
        {
            await ShowDialog(owner);
            return ok;
        }
    }

    static class Dialogs
    {
        public static async Task Message(Window owner, string text, string title = "Beamline")
        {
            var d = new FormDialog(title, "OK", false);
            d.AddBlock(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Foreground = Pal.B(Pal.Text) });
            await d.Run(owner);
        }

        public static async Task<bool> Confirm(Window owner, string text, string title, string yes = "Yes")
        {
            var d = new FormDialog(title, yes);
            d.AddBlock(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Foreground = Pal.B(Pal.Text) });
            return await d.Run(owner);
        }

        public static async Task<string> Prompt(Window owner, string title, string label, string def)
        {
            var d = new FormDialog(title);
            var tb = Ui.Txt(260); tb.Text = def;
            d.AddRow(label, tb);
            d.Opened += (s, e) => { tb.Focus(); tb.SelectAll(); };
            if (!await d.Run(owner)) return null;
            string t = (tb.Text ?? "").Trim();
            return t.Length == 0 ? null : t;
        }

        // colour picker: the same wheel as the Program page plus a hex box
        public static async Task<Color?> PickColor(Window owner, Color start, string title = "Pick a colour")
        {
            var d = new FormDialog(title);
            var wheel = new ColorWheel { Width = 420, Height = 300 };
            wheel.SetRgb(start.R / 255.0, start.G / 255.0, start.B / 255.0);
            var hex = Ui.Txt(100);
            Func<Color> cur = () => { double r, g, b; wheel.GetRgb(out r, out g, out b); return Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255)); };
            bool syncing = false;
            Action showHex = () => { var c = cur(); syncing = true; hex.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); syncing = false; };
            wheel.Changed = (r, g, b) => showHex();
            hex.TextChanged += (s, e) =>
            {
                if (syncing) return;
                string t = (hex.Text ?? "").Trim().TrimStart('#');
                int v;
                if (t.Length == 6 && int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out v))
                    wheel.SetRgb(((v >> 16) & 255) / 255.0, ((v >> 8) & 255) / 255.0, (v & 255) / 255.0);
            };
            showHex();
            d.AddBlock(wheel);
            d.AddRow("Hex", hex);
            if (!await d.Run(owner)) return null;
            return cur();
        }

        public static async Task<string> OpenFile(Window owner, string title, string filterName, params string[] patterns)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title, AllowMultiple = false,
                FileTypeFilter = new List<FilePickerFileType> { new FilePickerFileType(filterName) { Patterns = patterns }, FilePickerFileTypes.All },
            });
            return files.Count == 0 ? null : files[0].TryGetLocalPath();
        }

        public static async Task<string> SaveFile(Window owner, string title, string suggested, string filterName, string ext)
        {
            var f = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title, SuggestedFileName = suggested, DefaultExtension = ext,
                FileTypeChoices = new List<FilePickerFileType> { new FilePickerFileType(filterName) { Patterns = new[] { "*." + ext } } },
            });
            return f?.TryGetLocalPath();
        }
    }
}
