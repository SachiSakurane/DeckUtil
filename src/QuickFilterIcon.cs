using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace DeckUtil;

internal static class QuickFilterIcon
{
    private const int TextureSize = 72;
    private const int OutlineRadius = 3;
    private const int Channels = 4;
    private static readonly Color OutlineColor = new("ffd27b");
    private static readonly Color ExcludeOutlineColor = new("ff7771");
    private static readonly ConditionalWeakTable<Texture2D, Dictionary<Color, Textures>> Cache = new();

    public static Textures GetTextures(Texture2D icon, Color? tint = null)
    {
        var color = tint ?? Colors.White;
        var variants = Cache.GetValue(icon, _ => []);
        if (!variants.TryGetValue(color, out var textures))
        {
            textures = CreateTextures(icon, color);
            variants.Add(color, textures);
        }
        return textures;
    }

    private static Textures CreateTextures(Texture2D icon, Color tint)
    {
        // Cropping an AtlasTexture's compressed backing image directly produces an empty image.
        var atlas = icon as AtlasTexture;
        using var image = (atlas?.Atlas ?? icon).GetImage();
        if (image is null || image.IsEmpty() || (image.IsCompressed() && image.Decompress() != Error.Ok))
        {
            return new Textures(icon, icon, icon, icon);
        }

        image.Convert(Image.Format.Rgba8);
        var region = atlas is null ? new Rect2I(Vector2I.Zero, image.GetSize()) : (Rect2I)atlas.Region;
        using var sprite = image.GetRegion(region);
        var usedRect = sprite.GetUsedRect();
        if (!usedRect.HasArea())
        {
            return new Textures(icon, icon, icon, icon);
        }

        // Normalize the artwork inside the texture instead of scaling its transparent margins.
        using var artwork = sprite.GetRegion(usedRect);
        const int artworkSize = TextureSize - OutlineRadius * 2;
        float scale = (float)artworkSize / Math.Max(usedRect.Size.X, usedRect.Size.Y);
        int width = Math.Max(1, Mathf.RoundToInt(usedRect.Size.X * scale));
        int height = Math.Max(1, Mathf.RoundToInt(usedRect.Size.Y * scale));
        artwork.Resize(width, height, Image.Interpolation.Lanczos);

        using var padded = Image.CreateEmpty(TextureSize, TextureSize, false, Image.Format.Rgba8);
        var center = new Vector2I((TextureSize - width) / 2, (TextureSize - height) / 2);
        padded.BlitRect(artwork, new Rect2I(0, 0, width, height), center);
        byte[] pixels = padded.GetData();
        byte[] grayPixels = (byte[])pixels.Clone();
        TintArtwork(grayPixels, Colors.White);
        using var grayImage = Image.CreateFromData(TextureSize, TextureSize, false, Image.Format.Rgba8, grayPixels);
        if (tint != Colors.White)
        {
            TintArtwork(pixels, tint);
        }
        padded.SetData(TextureSize, TextureSize, false, Image.Format.Rgba8, pixels);
        return new Textures(ImageTexture.CreateFromImage(padded), ImageTexture.CreateFromImage(grayImage),
            CreateOutlineTexture(pixels, OutlineColor), CreateOutlineTexture(pixels, ExcludeOutlineColor));
    }

    private static void TintArtwork(byte[] pixels, Color tint)
    {
        for (int index = 0; index < pixels.Length; index += Channels)
        {
            // Weight each color by its perceived brightness and keep the alpha channel intact.
            byte gray = (byte)((2126 * pixels[index] + 7152 * pixels[index + 1] + 722 * pixels[index + 2] + 5000) / 10000);
            pixels[index] = (byte)Mathf.RoundToInt(gray * tint.R);
            pixels[index + 1] = (byte)Mathf.RoundToInt(gray * tint.G);
            pixels[index + 2] = (byte)Mathf.RoundToInt(gray * tint.B);
        }
    }

    private static Texture2D CreateOutlineTexture(byte[] pixels, Color color)
    {
        using var outlined = Image.CreateFromData(TextureSize, TextureSize, false, Image.Format.Rgba8,
            BuildOutline(pixels, TextureSize, TextureSize, color));
        return ImageTexture.CreateFromImage(outlined);
    }

    private static byte[] BuildOutline(byte[] source, int width, int height, Color outlineColor)
    {
        var pixels = (byte[])source.Clone();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int index = (y * width + x) * Channels;
                if (source[index + 3] == byte.MaxValue)
                {
                    continue;
                }

                byte alpha = 0;
                for (int dy = Math.Max(-OutlineRadius, -y); dy <= Math.Min(OutlineRadius, height - 1 - y); dy++)
                {
                    for (int dx = Math.Max(-OutlineRadius, -x); dx <= Math.Min(OutlineRadius, width - 1 - x); dx++)
                    {
                        if (dx * dx + dy * dy <= OutlineRadius * OutlineRadius)
                        {
                            int sample = ((y + dy) * width + x + dx) * Channels + 3;
                            alpha = Math.Max(alpha, source[sample]);
                        }
                    }
                }
                if (alpha == 0)
                {
                    continue;
                }

                var border = new Color(outlineColor, alpha / 255f);
                var foreground = Color.Color8(source[index], source[index + 1], source[index + 2], source[index + 3]);
                var blended = border.Blend(foreground);
                pixels[index] = (byte)blended.R8;
                pixels[index + 1] = (byte)blended.G8;
                pixels[index + 2] = (byte)blended.B8;
                pixels[index + 3] = (byte)blended.A8;
            }
        }
        return pixels;
    }

    internal sealed record Textures(Texture2D Normal, Texture2D Grayscale, Texture2D Included, Texture2D Excluded);
}
