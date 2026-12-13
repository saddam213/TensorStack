using Microsoft.Extensions.DependencyInjection;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TensorStack.Common.Common;
using TensorStack.WPF.Controls;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF
{
    public static class Common
    {
        public const double DragDistance = 20.0;
        public const string DefaultBlockedFileTypes = "exe, com, scr, pif, bat, cmd, ps1, psm1, psd1, ps1xml, vbs, vbe, js, jse, wsf, wsh, wsc, sct, hta, msi, msp, msix, appx, appinstaller, application, appref-ms, reg, lnk, url, website, scf, cpl, msc, chm, hlp, settingcontent-ms, library-ms, searchconnector-ms, diagcab, jar, py, pyw, pyz, rb, pl, php, ahk, docm, dotm, xlsm, xltm, xlam, pptm, ppam, iso, img, vhd, vhdx, dll, sys, inf";

        public readonly static string[] TextFileExtensions = [".txt", ".md"];
        public readonly static string[] ImageFileExtensions = [".bmp", ".jpg", ".jpeg", ".png", ".tif", ".tiff"];
        public readonly static string[] AudioFileExtensions = [".wav", ".mp3", ".aac", ".flac", ".m4a", ".ogg", ".mp4", ".mov", ".mkv", ".webm",];
        public readonly static string[] VideoFileExtensions = [".mp4", ".gif"];
        public static string TextFileFilter
        {
            get { return $"{Default.TextFiles} |*.txt;*.md;|{Default.AllFiles}|*.*"; }
        }

        public static string ImageFileFilter
        {
            get { return $"{Default.ImageFiles} |*.bmp;*.jpg;*.jpeg;*.png;*.gif;*.tif;*.tiff|{Default.AllFiles}|*.*"; }
        }

        public static string AudioFileFilter
        {
            get { return $"{Default.AudioFiles} |*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.mp4;*.mov;*.mkv;*.webm|{Default.AllFiles}|*.*"; }
        }

        public static string VideoFileFilter
        {
            get { return $"{Default.VideoFiles} |*.mp4;*.gif;|{Default.AllFiles}|*.*;"; }
        }


        /// <summary>
        /// Moves a file the app made, a crop or a capture, to the history folder so it is kept when the temporary folder is cleared.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <param name="filename">The filename.</param>
        /// <param name="prefix">The prefix of the file name in the history folder.</param>
        /// <returns>The file in the history folder, the file itself if it could not be moved.</returns>
        internal static string MoveToHistory(this IUIConfiguration configuration, string filename, string prefix)
        {
            if (string.IsNullOrEmpty(filename) || string.IsNullOrEmpty(configuration?.DirectoryHistory) || !File.Exists(filename))
                return filename;

            try
            {
                Directory.CreateDirectory(configuration.DirectoryHistory);
                var historyFile = Path.Combine(configuration.DirectoryHistory, $"{prefix}_{FileHelper.RandomFileName(Path.GetExtension(filename))}");
                File.Move(filename, historyFile);
                return historyFile;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Common] Failed to move file to history: {ex.Message}");
                return filename;
            }
        }


        public static WindowMainBase GetMainWindow(this IServiceProvider services)
        {
            return services.GetRequiredService<WindowMainBase>();
        }

        public static void UseWPFCommon(this IServiceProvider services)
        {
            services.GetRequiredService<DialogService>();
        }


        public static void AddWPFCommon<T>(this IServiceCollection services, DefaultUIConfiguration configuration) where T : WindowMainBase
        {
            services.AddWPFCommon<T, DefaultUIConfiguration>(configuration);
        }


        public static void AddWPFCommon<T, C>(this IServiceCollection services, C configuration) where T : WindowMainBase where C : class, IUIConfiguration
        {
            var types = Assembly.GetExecutingAssembly().GetTypes().ToList();
            types.AddRange(Assembly.GetAssembly(typeof(T)).GetTypes());

            // Theme, must be set before App resources are loaded
            ThemeDictionary.Theme = configuration.Theme;

            // Register Configuration
            services.AddSingleton<C>(configuration);
            var interfaces = typeof(C).GetInterfaces();
            foreach (var alias in interfaces)
            {
                services.AddSingleton(alias, sp => sp.GetRequiredService<C>());
            }

            // Register Services
            services.AddSingleton<DialogService>();
            services.AddSingleton<DownloadService>();
            services.AddSingleton<ComponentService>();
            services.AddSingleton<NavigationService>();

            // Register WindowBase
            services.AddSingleton<WindowMainBase, T>();

            // Register ViewControl (Singleton Only)
            foreach (var view in types.Where(type => typeof(ViewControl).IsAssignableFrom(type) && !type.IsAbstract))
            {
                services.AddSingleton(typeof(IViewControl), view);
            }

            // Register DialogControl
            foreach (var dialog in types.Where(type => type.BaseType == typeof(DialogControl)))
            {
                services.AddControl(dialog);
            }

            // Register Components
            foreach (var component in types.Where(type => type.BaseType == typeof(Component)))
            {
                services.AddControl(component);
            }
        }


        private static void AddControl(this IServiceCollection services, Type controlType)
        {
            if (controlType.IsSingletonControl())
            {
                services.AddSingleton(controlType);
                return;
            }
            services.AddTransient(controlType);
        }


        private static bool IsSingletonControl(this Type controlType)
        {
            return controlType.GetInterfaces().Contains(typeof(ILifetimeSingleton));
        }


        /// <summary>
        /// Converts color mask to Black & White mask. Transparent to Black to All other colors to White
        /// </summary>
        /// <param name="source">The source.</param>
        /// <param name="invert">if set to <c>true</c> invert Black & White.</param>
        /// <returns>WriteableBitmap.</returns>
        public static WriteableBitmap ToBlackWhiteMask(this BitmapSource source, bool invert)
        {
            if (source.Format != PixelFormats.Pbgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);

            var writeableBitmap = new WriteableBitmap(source);
            writeableBitmap.Lock();

            unsafe
            {
                const int white = unchecked((int)0xFFFFFFFF);
                const int black = unchecked((int)0xFF000000);

                int* pBuffer = (int*)writeableBitmap.BackBuffer;
                int totalPixels = writeableBitmap.PixelWidth * writeableBitmap.PixelHeight;

                int onValue = invert ? black : white;
                int offValue = invert ? white : black;

                for (int i = 0; i < totalPixels; i++)
                {
                    pBuffer[i] = (pBuffer[i] == 0) ? offValue : onValue;
                }
            }

            writeableBitmap.AddDirtyRect(new Int32Rect(0, 0, writeableBitmap.PixelWidth, writeableBitmap.PixelHeight));
            writeableBitmap.Unlock();
            writeableBitmap.Freeze();
            return writeableBitmap;
        }


        /// <summary>
        /// Converts to image to a Mask, Black to Transparent, All other colors to MaskColor
        /// </summary>
        /// <param name="source">The source.</param>
        /// <param name="maskColor">Color of the mask.</param>
        public static WriteableBitmap ToColorMask(this BitmapSource source, Color maskColor)
        {
            if (source.Format != PixelFormats.Pbgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);

            var writeableBitmap = new WriteableBitmap(source);
            writeableBitmap.Lock();

            unsafe
            {
                int* pBuffer = (int*)writeableBitmap.BackBuffer;
                int totalPixels = writeableBitmap.PixelWidth * writeableBitmap.PixelHeight;

                // Handle premultiplied alpha if maskColor is semi-transparent
                byte a = maskColor.A;
                byte r = (byte)((maskColor.R * a + 127) / 255);
                byte g = (byte)((maskColor.G * a + 127) / 255);
                byte b = (byte)((maskColor.B * a + 127) / 255);
                int maskPixel = (a << 24) | (r << 16) | (g << 8) | b;

                for (int i = 0; i < totalPixels; i++)
                {
                    int currentPixel = pBuffer[i];
                    byte pixB = (byte)(currentPixel & 0xFF);
                    byte pixG = (byte)((currentPixel >> 8) & 0xFF);
                    byte pixR = (byte)((currentPixel >> 16) & 0xFF);
                    byte pixA = (byte)((currentPixel >> 24) & 0xFF);

                    // Mask only if it has Alpha AND isn't Black, threshold to catch JPEG noise
                    bool isTransparent = pixA == 0;
                    bool isBlack = pixR < 10 && pixG < 10 && pixB < 10;
                    if (isTransparent || isBlack)
                    {
                        pBuffer[i] = 0; // Turn black/transparent background into empty space
                    }
                    else
                    {
                        pBuffer[i] = maskPixel; // Turn everything else (White/Colors) into mask color
                    }
                }
            }

            writeableBitmap.AddDirtyRect(new Int32Rect(0, 0, writeableBitmap.PixelWidth, writeableBitmap.PixelHeight));
            writeableBitmap.Unlock();
            writeableBitmap.Freeze();
            return writeableBitmap;
        }


        public static RenderTargetBitmap CreateBitmap(this UIElement element, int width, int height)
        {
            var renderBitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(new Size(width, height)));
            element.UpdateLayout();
            renderBitmap.Render(element);
            renderBitmap.Freeze();
            return renderBitmap;
        }


        public static string GetRemainingTime(this FileDownloadProgress progress)
        {
            var bytesLeft = progress.TotalSize - progress.TotalBytes;
            if (bytesLeft <= 0)
                return Default.Complete;

            if (progress.BytesSec == 0)
                return $"{Default.Calculating}...";

            var secondsLeft = bytesLeft / progress.BytesSec;
            var timeSpan = TimeSpan.FromSeconds(secondsLeft);
            if (timeSpan.TotalDays >= 1)
                return string.Format(Default.TimeRemainingFormat, $"{timeSpan.Days}d {timeSpan.Hours}h");
            else if (timeSpan.TotalHours >= 1)
                return string.Format(Default.TimeRemainingFormat, $"{timeSpan.Hours}h {timeSpan.Minutes}m");
            else if (timeSpan.TotalMinutes >= 1)
                return string.Format(Default.TimeRemainingFormat, $"{timeSpan.Minutes}m {timeSpan.Seconds}s");

            return string.Format(Default.TimeRemainingFormat, $"{timeSpan.Seconds}s");
        }


        public static string GetEmbeddedResource(string resourceName)
        {
            var assembly = Assembly.GetExecutingAssembly();
            using (var resourceStream = assembly.GetManifestResourceStream(resourceName))
            {
                if (resourceStream == null)
                    return string.Empty;

                using (var streamReader = new StreamReader(resourceStream, Encoding.UTF8))
                {
                    return streamReader.ReadToEnd();
                }
            }
        }
    }
}