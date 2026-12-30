using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using ADOFAI;
using DG.Tweening;
using HarmonyLib;
using Potato;
using UnityEngine;

internal sealed partial class VirtualFixture
{
    // Work that repeats every frame although its result stays the same.
    internal static void IdleWork()
    {
        object title = new(), other = new();
        FixedFrameOverhead.Forget();
        Check(FixedFrameOverhead.MayShow(title, true, 10), "A text appears at once");
        Check(!FixedFrameOverhead.MayShow(title, true, 10.01f) && !FixedFrameOverhead.MayShow(title, true, 10.24f), "A text that another mod hides again stays hidden");
        Check(FixedFrameOverhead.MayShow(title, true, 10.26f) && !FixedFrameOverhead.MayShow(title, true, 10.3f), "It gets another chance now and then");
        Check(FixedFrameOverhead.MayShow(title, false, 10.31f) && FixedFrameOverhead.MayShow(title, true, 10.32f), "The game's own switching stays immediate");
        Check(FixedFrameOverhead.MayShow(other, true, 10.33f), "Another text does not wait");
        Check(!FixedFrameOverhead.MayShow(title, true, 10.34f) && !FixedFrameOverhead.MayShow(other, true, 10.35f), "Two alternating hidden texts both stay throttled");

        Check(RewiredOpt.Interval(false, false) == .25f && RewiredOpt.Interval(true, true) == 0 &&
            RewiredOpt.Interval(true, false) is > 0 and <= .01f, "Input polling");

        Check(FixedFrameOverhead.NewBlock(title, 5) && !FixedFrameOverhead.NewBlock(title, 5) && FixedFrameOverhead.NewBlock(title, 5.02) &&
            FixedFrameOverhead.NewBlock(other, 5.02) && FixedFrameOverhead.NewBlock(title, 5.02) && FixedFrameOverhead.NewBlock(title, 0), "Audio blocks");
        FixedFrameOverhead.Forget();
        // Nothing scans again after a pause.
        var hidden = (System.Collections.IDictionary)AccessTools.Field(typeof(IdleUi), "hidden").GetValue(null);
        hidden.Add(FormatterServices.GetUninitializedObject(typeof(scrFloor)),
            Array.CreateInstance(hidden.GetType().GetGenericArguments()[1].GetElementType(), 0));
        IdleUi.Release();
        Check(hidden.Count == 1, "A pause forgets the hidden panels");
        hidden.Clear();

        Check(GcPace.Slice(false, .002f, 3_000_000) == 1_000_000 && GcPace.Slice(false, .007f, 3_000_000) is > 1_700_000 and < 1_800_000 &&
            GcPace.Slice(false, 1, 3_000_000) == 3_000_000 && GcPace.Slice(true, 1, 3_000_000) == 500_000 &&
            GcPace.Slice(false, 1, 400_000) == 400_000 && GcPace.Slice(true, 1, 400_000) == 400_000, "Collector time per frame");
        Console.WriteLine("Hidden title, resting joystick, pause, collector time and audio blocks PASS");
        ParallaxRows();
        Program.InputPaths();
    }

    // A row whose parallax an event moves is visited on every frame until that tween is over, and not for the rest of the level.
    private static void ParallaxRows()
    {
        T Shell<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
        var rows = (HashSet<scrDecoration>)AccessTools.Field(typeof(DecorationRuntimeFastPathModule), "restless").GetValue(null);
        var active = AccessTools.Property(typeof(Tween), "active");
        var tween = Shell<DG.Tweening.Core.TweenerCore<Vector2, Vector2, DG.Tweening.Plugins.Options.VectorOptions>>();
        var d = Shell<scrVisualDecoration>();
        d.eventTweens = new Dictionary<TweenType, Tween> { [TweenType.Parallax] = tween };
        active.SetValue(tween, true);
        Check(!DecorationRuntimeFastPathModule.Shifting(d), "a row without a parallax event");
        rows.Add(d);
        int visits = 0;
        for (int frame = 0; frame < 1000; frame++)
        {
            if (frame == 60) active.SetValue(tween, false);
            if (DecorationRuntimeFastPathModule.Shifting(d)) visits++;
        }
        Check(visits == 60 && rows.Count == 0, $"a row moved by parallax for 60 frames is visited on {visits} of 1000");
        rows.Add(d);
        d.eventTweens.Clear();
        Check(!DecorationRuntimeFastPathModule.Shifting(d) && rows.Count == 0, "a row whose tween is gone");
        Console.WriteLine("Rows after a parallax event PASS");
    }

    // The quickest way through the motion blur reads one velocity per pixel, which is right only while no pixel moves by half its size.
    internal static void MotionBlur()
    {
        var random = new System.Random(4);
        float Any(float most) => (float)(random.NextDouble() * 2 - 1) * most;
        int still = 0, moving = 0;
        for (int n = 0; n < 20000; n++)
        {
            var (width, height) = n % 2 == 0 ? (1920f, 1080f) : (1366f, 768f);
            float scale = n % 3 == 0 ? .375f : .1f + (float)random.NextDouble();
            var view = Matrix4x4.identity;
            float most = n % 5 == 0 ? .01f : .001f;
            (view.m00, view.m01, view.m03) = (1 + Any(most), Any(most), Any(most));
            (view.m10, view.m11, view.m13) = (Any(most), 1 + Any(most), Any(most));
            double longest = 0;
            for (int y = 0; y <= 8; y++)
                for (int x = 0; x <= 8; x++)
                {
                    double u = x / 4.0 - 1, v = y / 4.0 - 1;
                    double across = (u - (view.m00 * u + view.m01 * v + view.m03)) * width * scale / 2;
                    double up = (v - (view.m10 * u + view.m11 * v + view.m13)) * height * scale / 2;
                    longest = Math.Max(longest, Math.Sqrt(across * across + up * up));
                }
            bool says = MotionPasses.Still(view, width, height, scale);
            Check(Math.Abs(longest - .49) < 1e-4 || says == longest < .49, $"Motion blur of a view that moves by {longest} pixels");
            if (says) still++; else moving++;
        }
        Check(still > 1000 && moving > 1000, "Views that move and views that do not");
        var turned = Matrix4x4.identity;
        Check(MotionPasses.Still(turned, 1920, 1080, .375f), "A view at rest");
        turned.m31 = 1e-6f;
        Check(!MotionPasses.Still(turned, 1920, 1080, .375f), "A view with perspective");
        turned.m31 = 0;
        turned.m03 = float.NaN;
        Check(!MotionPasses.Still(turned, 1920, 1080, .375f), "A broken view");
        // Both directions of the Movie blur together: every sample keeps its weight and its place.
        foreach (float step in new[] { .5f, .73f, -1.4f, 2.08f, 11.7f, -31.4f })
        {
            int even = MovieBlur.Weigh(step, out int count);
            Check(even <= count && count is > 0 and <= 20, $"Movie blur of {step} pixels reads {count} times");
            double sum = 0, place = 0;
            for (int i = 0; i < count; i++)
            {
                sum += MovieBlur.Steps[i].y;
                place += MovieBlur.Steps[i].y * (MovieBlur.Steps[i].x + (i < even ? 0 : .5));
            }
            Check(Math.Abs(sum - 1) < 1e-5 && Math.Abs(place + .5 * step) < 1e-4 * Math.Max(1, Math.Abs(step)), $"Movie blur of {step} pixels");
        }
        Console.WriteLine("Motion blur PASS");
    }

    // Mirrors and background filters keep the cameras apart only while they are on, which each frame decides.
    internal static void MergedCameras()
    {
        static LevelEvent Event(LevelEventType type, string key = null, object value = null)
        {
            var e = new LevelEvent(1, type);
            if (key != null) e[key] = value;
            return e;
        }
        static bool Merges(LevelEvent action = null, LevelEvent image = null, string script = "")
        {
            var level = new LevelData { miscSettings = new LevelEvent(0, LevelEventType.MiscSettings, GCS.settingsInfo["MiscSettings"]) };
            level.miscSettings["customClass"] = script;
            if (action != null) level.levelEvents.Add(action);
            if (image != null) level.decorations.Add(image);
            return CameraChain.Stock(level);
        }
        Check(Merges() && Merges(Event(LevelEventType.HallOfMirrors)), "A level with mirrors merges its cameras");
        Check(Merges(Event(LevelEventType.SetFilterAdvanced, "plane", FilterPlane.Background)), "A level with background filters merges its cameras");
        Check(!Merges(Event(LevelEventType.AddComponent)) && !Merges(Event(LevelEventType.CallMethod)) && !Merges(script: "Script") &&
            Merges(image: Event(LevelEventType.AddDecoration, "components", "")) &&
            !Merges(image: Event(LevelEventType.AddDecoration, "components", "Script")), "Custom scripts keep the stock cameras");
        Console.WriteLine("Merged cameras PASS");
        FrozenFilters();
    }

    // A frame that nobody sees is left out only while every filter keeps nothing but the usual clock.
    private static void FrozenFilters()
    {
        foreach (var type in new[] { typeof(CameraFilterPackLegacy_Film_Grain), typeof(CameraFilterPackLegacy_Color_Sepia), typeof(CameraFilterPack_Color_Noise) })
            Check(CameraChain.Inspect(type) == CameraChain.Clock.Own, $"{type.Name} keeps a clock");
        foreach (var type in new[] { typeof(CameraFilterPackLegacy_Pixel_Pixelisation), typeof(VideoBloom) })
            Check(CameraChain.Inspect(type) == CameraChain.Clock.None, $"{type.Name} keeps nothing");
        foreach (var type in new[] { typeof(CameraFilterPack_3D_Fog_Smoke), typeof(CameraFilterPack_Rain_RainFX), typeof(UnityStandardAssets.ImageEffects.CameraMotionBlur) })
            Check(CameraChain.Inspect(type) == CameraChain.Clock.Unknown, $"{type.Name} keeps more than a clock");
        int[] kinds = new int[3];
        foreach (var type in AccessTools.GetTypesFromAssembly(typeof(scrCamera).Assembly).Concat(AccessTools.GetTypesFromAssembly(typeof(CameraFilterPackLegacy_Film_Grain).Assembly)))
            if (type.Name.StartsWith("CameraFilterPack", StringComparison.Ordinal) && FilterGpuPassModule.Render(type) != null) kinds[(int)CameraChain.Inspect(type)]++;
        Console.WriteLine($"Filters of unseen frames PASS: {kinds[0]} keep nothing, {kinds[1]} a clock, {kinds[2]} more");
    }
}
