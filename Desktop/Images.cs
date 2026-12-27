using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GoblinGPT;

public partial class MainWindow
{
    readonly Dictionary<(string,long?),BitmapSource> imageDrafts = [];
    const string ImageMarker = "[Image attached]\n";

    void ShowImage(BitmapSource? image)
    {
        Thumbnail.Source = image;
        Attachment.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void RemoveImage(object sender, RoutedEventArgs e)
    {
        ShowImage(null);
        Question.Focus();
    }

    static string? ImagePath(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files) return null;
        return Path.GetExtension(files[0]).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" => files[0],
            _ => null
        };
    }

    void ImageDrag(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        e.Effects = ImagePath(e.Data) == null ? DragDropEffects.None : e.AllowedEffects & DragDropEffects.Copy;
    }

    void ImageDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!e.AllowedEffects.HasFlag(DragDropEffects.Copy) || ImagePath(e.Data) is not string path) return;
        try
        {
            AttachFile(path);
            e.Effects = DragDropEffects.Copy;
            Question.Focus();
        }
        catch (Exception)
        {
            Note.Text = "Could not open that image. Try another file or paste a screenshot.";
        }
    }

    void AttachFile(string path)
    {
        using var stream = File.OpenRead(path);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze();
        ShowImage(image);
    }

    void PreviewPaste(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            e.Handled = TryPasteImage();
    }

    void PasteImage(object sender, RoutedEventArgs e)
    {
        if (!TryPasteImage()) Note.Text = "Copy an image or take a screenshot with Win+Shift+S first.";
        Question.Focus();
    }

    bool TryPasteImage()
    {
        try
        {
            BitmapSource? image;
            if (Clipboard.GetData("PNG") is Stream png)
            {
                using (png)
                    image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            else
            {
                var bitmap = Clipboard.GetImage();
                if (bitmap == null) return false; // Let the text box handle ordinary paste.
                // Clipboard DIBs can have zeroes in the unused alpha channel.
                image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
            }
            image.Freeze();
            ShowImage(image);
        }
        catch (Exception)
        {
            Note.Text = "Could not read the clipboard image. Copy it again and retry.";
        }
        return true;
    }

    static byte[] EncodeImage(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        // The default overload reads metadata from the UI thread's decoder even on a frozen frame.
        encoder.Frames.Add(BitmapFrame.Create(image, null, null, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    static (byte[] Png, byte[]? Preview) PrepareImage(BitmapSource image)
    {
        var png = EncodeImage(image);
        try
        {
            double scale = 1280d / Math.Max(image.PixelWidth, image.PixelHeight);
            BitmapSource small = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
            var jpeg = new JpegBitmapEncoder { QualityLevel = 85 };
            jpeg.Frames.Add(BitmapFrame.Create(small, null, null, null));
            using var stream = new MemoryStream();
            jpeg.Save(stream);
            return (png, stream.ToArray());
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // An unsupported preview format must not block sending the original.
            return (png, null);
        }
    }

    static BitmapImage DecodePreview(byte[] bytes, int limit = 0)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        if (limit > 0)
        {
            using var header = new MemoryStream(bytes);
            var frame = BitmapFrame.Create(header, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (frame.PixelWidth > limit && frame.PixelWidth >= frame.PixelHeight) image.DecodePixelWidth = limit;
            else if (frame.PixelHeight > limit) image.DecodePixelHeight = limit;
        }
        image.EndInit();
        image.Freeze();
        return image;
    }

    Button? PreviewButton(byte[] bytes)
    {
        BitmapImage thumbnail;
        try { thumbnail = DecodePreview(bytes, 320); }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null; // Keep the attachment marker if the saved image is unreadable.
        }
        var button = new Button {
            Content = new Image { Source = thumbnail, MaxWidth = 300, MaxHeight = 180, Stretch = Stretch.Uniform },
            ToolTip = "Enlarge image", Padding = new Thickness(0), Margin = new Thickness(0,4,0,6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "Enlarge attached image");
        button.Click += (_, _) => ShowViewer(DecodePreview(bytes));
        return button;
    }

    void ShowViewer(BitmapSource image)
    {
        var viewer = new Window {
            Owner = this, Title = $"GoblinGPT · {image.PixelWidth} × {image.PixelHeight} · Esc to close",
            Background = Background, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(SystemParameters.WorkArea.Width * .9, Math.Max(420, image.PixelWidth + 32)),
            Height = Math.Min(SystemParameters.WorkArea.Height * .9, Math.Max(260, image.PixelHeight + 56)),
            Content = new Image { Source = image, Stretch = Stretch.Uniform, Margin = new Thickness(8) }
        };
        viewer.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) viewer.Close(); };
        viewer.ShowDialog();
    }

    void EnlargeDraft(object sender, MouseButtonEventArgs e)
    {
        if (Thumbnail.Source is BitmapSource image) ShowViewer(image);
    }

    internal void CheckImages()
    {
        var sample = BitmapSource.Create(1,1,96,96,PixelFormats.Bgr24,null,new byte[]{0,0,255},3);
        sample.Freeze();
        var original = selected;
        ShowImage(sample);
        SelectChat(null);
        if (Thumbnail.Source != null) throw new Exception("Image leaked between chats");
        SelectChat(original);
        if (Thumbnail.Source != sample) throw new Exception("Lost image draft");
        ShowImage(null);
        var bytes = EncodeImage(sample);
        var path = Path.Combine(root, "drop.PNG");
        File.WriteAllBytes(path, bytes);
        var drop = new DataObject(DataFormats.FileDrop, new[] { path });
        if (ImagePath(drop) != path ||
            ImagePath(new DataObject(DataFormats.FileDrop, new[] { path, path })) != null ||
            ImagePath(new DataObject(DataFormats.FileDrop, new[] { "test.txt" })) != null)
            throw new Exception("File drop filtering failed");
        AttachFile(path);
        File.Delete(path);
        if (Thumbnail.Source is not BitmapSource { IsFrozen: true } dropped)
            throw new Exception("Dropped image unavailable after closing file");
        // Both clipboard PNGs and dropped files use a frame decoded on the UI thread.
        var prepared = Task.Run(() => PrepareImage(dropped)).GetAwaiter().GetResult();
        bytes = prepared.Png;
        if (prepared.Preview == null || DecodePreview(prepared.Preview).PixelWidth != 1)
            throw new Exception("Small preview missing or enlarged");
        using var encoded = new MemoryStream(bytes);
        var result = BitmapFrame.Create(encoded);
        var pixel = new byte[3];
        new FormatConvertedBitmap(result, PixelFormats.Bgr24, null, 0).CopyPixels(pixel, 3, 0);
        if (!pixel.SequenceEqual(new byte[] { 0, 0, 255 })) throw new Exception("Image pixel changed");
        var large = BitmapSource.Create(1920,1080,96,96,PixelFormats.Bgr32,null,new byte[1920*1080*4],1920*4);
        using var source = new MemoryStream(EncodeImage(large));
        var frame = BitmapFrame.Create(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        var (full, preview) = Task.Run(() => PrepareImage(frame)).GetAwaiter().GetResult();
        if (preview == null || DecodePreview(preview) is not { PixelWidth: 1280, PixelHeight: 720 } ||
            DecodePreview(full).PixelWidth != 1920) throw new Exception("Incorrect attachment dimensions");
        Append(original!.Value, "You", ImageMarker + "Check this", preview);
        SelectChat(null);
        SelectChat(original);
        if (Chat.Children[^1] is not Border { Child: StackPanel panel } ||
            panel.Children[0] is not Button { Content: Image { Source: BitmapSource { PixelWidth: 320 } } } ||
            panel.Children[1] is not TextBox { Text: "Check this" })
            throw new Exception("Saved image did not render with its message");
        ShowImage(null);
        var inputs = JsonSerializer.SerializeToElement(Advisor.Inputs("test",bytes));
        if (inputs[1].GetProperty("type").GetString() != "image" ||
            inputs[1].GetProperty("url").GetString() != "data:image/png;base64," + Convert.ToBase64String(bytes) ||
            Advisor.Inputs("test",null).Length != 1) throw new Exception("Invalid image input");
    }
}
