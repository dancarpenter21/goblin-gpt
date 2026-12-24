using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GoblinGPT;

public partial class MainWindow
{
    readonly Dictionary<(string,long?),BitmapSource> imageDrafts = [];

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
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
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
        if (Thumbnail.Source is not BitmapSource { IsFrozen: true } dropped || EncodeImage(dropped).Length == 0)
            throw new Exception("Dropped image unavailable after closing file");
        ShowImage(null);
        var inputs = JsonSerializer.SerializeToElement(Advisor.Inputs("test",bytes));
        if (inputs[1].GetProperty("type").GetString() != "image" ||
            inputs[1].GetProperty("url").GetString() != "data:image/png;base64," + Convert.ToBase64String(bytes) ||
            Advisor.Inputs("test",null).Length != 1) throw new Exception("Invalid image input");
    }
}
