// Draws numbered boxes on the user-guide screenshots.
// Run from the repository root: dotnet run tools/annotate-screenshots.cs -- <folder with the raw screenshots>
// tools/screenshots.json lists each screenshot and its boxes, in raw-image pixels. The output goes to docs/images.
#:package SkiaSharp@3.119.4
#:property PublishAot=false

using System.Text.Json;
using SkiaSharp;

if (args.Length != 1) { Console.Error.WriteLine("Pass the folder that contains the raw screenshots."); return 2; }
var shots = JsonSerializer.Deserialize<Dictionary<string, Box[]>>(File.ReadAllText("tools/screenshots.json"),
    new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
var accent = SKColor.Parse("#E5484D");
using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 20);
using var stroke = new SKPaint { Color = accent, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true };
using var fill = new SKPaint { Color = accent, IsAntialias = true };
using var halo = new SKPaint { Color = SKColors.White, IsAntialias = true };
using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };

foreach (var (name, boxes) in shots)
{
    using var bitmap = SKBitmap.Decode(Path.Combine(args[0], name)) ?? throw new FileNotFoundException(name);
    using var canvas = new SKCanvas(bitmap);
    foreach (var box in boxes)
        canvas.DrawRoundRect(new SKRect(box.X, box.Y, box.X + box.W, box.Y + box.H), 6, 6, stroke);
    // The badges go next to their box, so they do not hide the control. They are drawn last, so a box never covers a number.
    foreach (var box in boxes)
    {
        const float radius = 16, gap = radius + 6;
        var side = box.Side ?? (box.X - gap * 2 >= 0 ? "left" : "right");
        var (x, y) = side switch
        {
            "right" => (box.X + box.W + gap, box.Y + box.H / 2),
            "top" => (box.X + box.W / 2, box.Y - gap),
            "bottom" => (box.X + box.W / 2, box.Y + box.H + gap),
            _ => (box.X - gap, box.Y + box.H / 2),
        };
        x = Math.Clamp(x, radius + 2, bitmap.Width - radius - 2);
        y = Math.Clamp(y, radius + 2, bitmap.Height - radius - 2);
        canvas.DrawCircle(x, y, radius + 2, halo);
        canvas.DrawCircle(x, y, radius, fill);
        var label = box.N.ToString();
        canvas.DrawText(label, x, y + 7, SKTextAlign.Center, font, text);
    }
    using var output = File.Create(Path.Combine("docs/images", name));
    bitmap.Encode(output, SKEncodedImageFormat.Png, 100);
    Console.WriteLine($"docs/images/{name}: {boxes.Length} boxes");
}
return 0;

// Side is left, right, top, or bottom. The default is left, or right when the box is at the left edge.
record Box(int N, float X, float Y, float W, float H, string? Side = null);
