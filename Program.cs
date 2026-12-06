using Avalonia;
using System;
using System.Collections.Generic;

namespace GeoAPP;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Windows (x64 + Snapdragon ARM64): prefer ANGLE/EGL → iGPU (Adreno/AMD/Intel),
            // then software. Composition uses WinUI/DirectComposition when available.
            .With(new Win32PlatformOptions
            {
                RenderingMode = new List<Win32RenderingMode>
                {
                    Win32RenderingMode.AngleEgl,
                    Win32RenderingMode.Software
                },
                CompositionMode = new List<Win32CompositionMode>
                {
                    Win32CompositionMode.WinUIComposition,
                    Win32CompositionMode.DirectComposition,
                    Win32CompositionMode.RedirectionSurface
                }
            })
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
