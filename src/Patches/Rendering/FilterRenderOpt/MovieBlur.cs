using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace Potato;

// CameraFilterPack_Blur_Movie at a factor of 0 in two directions instead of 100 reads. MovieBlur.glsl explains the passes.
// The game mixes the four pixels around each sample once, the two directions would do it twice and blur more. The image that
// is half a pixel further keeps the difference at 1 or 2 of 255, in a few pixels of a screen up to 4. Below half a pixel between samples it can be more, and
// the border that a wide blur needs costs more than it saves. Those stay the game's.
internal static class MovieBlur
{
    private const int MostSteps = 24, Border = 12;
    private static readonly int shiftId = Shader.PropertyToID("_Shift"), texelId = Shader.PropertyToID("_Texel"),
        stepsId = Shader.PropertyToID("_Steps"), mainId = Shader.PropertyToID("_MainTex"), halfId = Shader.PropertyToID("_PotatoHalf");
    private static readonly RenderTexture[] images = new RenderTexture[2];
    private static readonly Vector4[] steps = new Vector4[MostSteps];
    private static readonly float[] weights = new float[2 * MostSteps];
    private static readonly int[] knots = new int[2 * MostSteps];
    private static Material spread, join;
    private static bool failed;

    internal static void Load(Shader first, Shader second, Shader original)
    {
        if (!original || !SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_UNorm, GraphicsFormatUsage.Render))
        {
            Main.Warn("Movie blur uses the game shader: missing reference shader or unsupported target format.");
            return;
        }
        int worst = 256;
        try
        {
            spread = new Material(first) { hideFlags = HideFlags.HideAndDontSave };
            join = new Material(second) { hideFlags = HideFlags.HideAndDontSave };
            worst = Test(original);
        }
        catch (Exception ex) { Main.Warn($"The Movie blur self-test stopped: {ex.Message}"); }
        Release();
        Main.Log($"Movie blur self-test: differs by up to {worst} of 255");
        if (worst <= 4) return;
        Main.Warn("The Movie blur keeps the game's own pass.");
        Shutdown();
    }

    // False when the game's own pass has to draw.
    internal static bool Draw(float radius, float factor, RenderTexture source, RenderTexture output) =>
        Main.Settings.FastMovieBlur && source.width == Screen.width && source.height == Screen.height && Blur(radius, factor, source, output);

    private static bool Blur(float radius, float factor, RenderTexture source, RenderTexture output)
    {
        int width = source.width, height = source.height, most = width / Border;
        float step = 2 * radius / width;
        if (!join || failed || factor != 0f || !(Math.Abs(step) >= .5f) || !(Math.Abs(step) * 5 <= most - 2) ||
            source.filterMode != FilterMode.Bilinear || source.wrapModeU != TextureWrapMode.Clamp || source.wrapModeV != TextureWrapMode.Clamp) return false;
        if (!Prepare(width + 2 * most, height + 2 * most)) return false;
        int border = Mathf.CeilToInt(Math.Abs(step) * 5) + 2, even = Weigh(step, out int count);
        spread.SetTexture(mainId, source);
        spread.SetVector(texelId, new Vector4(1f / width, 1f / height));
        for (int i = 0; i < (even < count ? 2 : 1); i++)
        {
            spread.SetVector(shiftId, new Vector4(i * .5f - border, i * -.5f - border, step));
            Graphics.SetRenderTarget(images[i]);
            GL.Viewport(new Rect(0, 0, width + 2 * border, height + 2 * border));
            GL.PushMatrix();
            GL.LoadOrtho();
            spread.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Vertex3(0, 0, 0); GL.Vertex3(0, 1, 0); GL.Vertex3(1, 1, 0); GL.Vertex3(1, 0, 0);
            GL.End();
            GL.PopMatrix();
        }
        join.SetTexture(halfId, images[1]);
        join.SetVectorArray(stepsId, steps);
        join.SetVector(shiftId, new Vector4(even, count, border));
        Graphics.Blit(images[0], output, join);
        return true;
    }

    // The ten samples along (1, -1), each as a mix of the two half pixels around it. Equal places join. Returns how many whole
    // pixels there are; the half ones follow them.
    internal static int Weigh(float step, out int count)
    {
        int n = 0;
        void Add(int knot, float weight)
        {
            if (weight == 0) return;
            for (int i = 0; i < n; i++)
                if (knots[i] == knot) { weights[i] += weight; return; }
            knots[n] = knot;
            weights[n++] = weight;
        }
        for (int j = -5; j < 5; j++)
        {
            float at = j * step * 2;
            int knot = Mathf.FloorToInt(at);
            Add(knot, .1f * (1 - (at - knot)));
            Add(knot + 1, .1f * (at - knot));
        }
        count = 0;
        int even = 0;
        for (int half = 0; half < 2; half++)
        {
            for (int i = 0; i < n; i++)
                if ((knots[i] & 1) == half) steps[count++] = new Vector4(knots[i] >> 1, weights[i]);
            if (half == 0) even = count;
        }
        return even;
    }

    internal static ReadOnlySpan<Vector4> Steps => steps;

    private static bool Prepare(int width, int height)
    {
        if (images[0] && images[1] && images[0].width == width && images[0].height == height && images[0].IsCreated() && images[1].IsCreated()) return true;
        Release();
        for (int i = 0; i < 2; i++)
        {
            images[i] = new RenderTexture(width, height, 0, GraphicsFormat.R16G16B16A16_UNorm)
            {
                hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            if (images[i].Create()) continue;
            Main.Warn("Movie blur uses the game shader: could not allocate the intermediate image.");
            Release();
            failed = true;
            return false;
        }
        return true;
    }

    // The largest difference from the game's shader, over flat areas, hard edges and single pixels.
    private static int Test(Shader original)
    {
        const int width = 240, height = 136;
        var pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            int x = i % width, y = i / width;
            pixels[i] = x < 80 ? new Color32((byte)(x * 3), (byte)y, 40, 255) :
                x < 160 ? (x / 9 + y / 7) % 2 == 0 ? new Color32(250, 30, 5, 255) : new Color32(10, 200, 240, 128) :
                (x * 7 + y * 13) % 31 == 0 ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
        }
        var active = RenderTexture.active;
        var picture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var read = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var game = new Material(original);
        RenderTexture Rent() => RenderTexture.GetTemporary(new RenderTextureDescriptor(width, height, GraphicsFormat.R8G8B8A8_UNorm, 0));
        RenderTexture source = Rent(), want = Rent(), got = Rent();
        try
        {
            picture.SetPixels32(pixels);
            picture.Apply(false);
            source.filterMode = FilterMode.Bilinear;
            source.wrapMode = TextureWrapMode.Clamp;
            Graphics.Blit(picture, source);
            Color32[] Pixels(RenderTexture from)
            {
                RenderTexture.active = from;
                read.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                return read.GetPixels32();
            }
            int worst = 0;
            foreach (float step in new[] { .57f, -1.3f, 2.08f, 3.4f })
            {
                float radius = step * width / 2;
                game.SetFloat("_Radius", radius);
                game.SetFloat("_Factor", 0);
                game.SetVector("_ScreenResolution", new Vector4(width, height));
                Graphics.Blit(source, want, game);
                if (!Blur(radius, 0, source, got)) return 256;
                Color32[] a = Pixels(want), b = Pixels(got);
                for (int i = 0; i < a.Length; i++)
                    worst = Math.Max(worst, Math.Max(Math.Max(Math.Abs(a[i].r - b[i].r), Math.Abs(a[i].g - b[i].g)),
                        Math.Max(Math.Abs(a[i].b - b[i].b), Math.Abs(a[i].a - b[i].a))));
            }
            return worst;
        }
        finally
        {
            RenderTexture.active = active;
            foreach (var image in new[] { source, want, got })
            {
                image.filterMode = FilterMode.Bilinear;
                RenderTexture.ReleaseTemporary(image);
            }
            foreach (Object item in new Object[] { picture, read, game }) Object.DestroyImmediate(item);
        }
    }

    internal static void Release()
    {
        for (int i = 0; i < images.Length; i++)
        {
            if (images[i])
            {
                images[i].Release();
                Object.DestroyImmediate(images[i]);
            }
            images[i] = null;
        }
    }

    internal static void Shutdown()
    {
        Release();
        if (spread) Object.DestroyImmediate(spread);
        if (join) Object.DestroyImmediate(join);
        spread = join = null;
        failed = false;
    }
}
