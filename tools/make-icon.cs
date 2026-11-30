// Renders assets/logo.svg into assets/refscope.ico (16, 24, 32, 48 and 256 px PNG frames).
// Run from the repository root: dotnet run tools/make-icon.cs
#:package Svg.Skia@5.2.4
#:property PublishAot=false

using SkiaSharp;
using Svg.Skia;

int[] sizes = [16, 24, 32, 48, 256];
using var svg = new SKSvg();
var picture = svg.Load("assets/logo.svg") ?? throw new InvalidOperationException("Cannot read assets/logo.svg.");

var frames = sizes.Select(size =>
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
    surface.Canvas.Clear(SKColors.Transparent);
    surface.Canvas.Scale(size / picture.CullRect.Width, size / picture.CullRect.Height);
    surface.Canvas.DrawPicture(picture);
    using var image = surface.Snapshot();
    return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
}).ToArray();

// ICO container with PNG frames. A size byte of 0 means 256 px.
using var writer = new BinaryWriter(File.Create("assets/refscope.ico"));
writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
var offset = 6 + 16 * sizes.Length;
for (var i = 0; i < sizes.Length; i++)
{
    writer.Write((byte)(sizes[i] % 256)); writer.Write((byte)(sizes[i] % 256));
    writer.Write((byte)0); writer.Write((byte)0);
    writer.Write((short)1); writer.Write((short)32);
    writer.Write(frames[i].Length); writer.Write(offset);
    offset += frames[i].Length;
}
foreach (var frame in frames) writer.Write(frame);
