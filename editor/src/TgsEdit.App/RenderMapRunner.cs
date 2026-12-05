using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TgsEdit.App.Controls;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App
{
    /// <summary>
    /// 诊断命令：TgsEdit.exe --render-map &lt;任务.mis&gt; --game &lt;游戏目录&gt; --out &lt;png&gt;
    /// 用「游戏渲染」视图（HexMapView.GameMode，真实 data1.mfm 贴图、真实投影）把整张地图
    /// 按 1:1 渲染成一张 PNG。用于随机地图生成后的地形/海岸/过渡帧人工核对与交付截图。
    /// 不写游戏文件、不改任务数据。
    /// </summary>
    public static class RenderMapRunner
    {
        public static bool IsRenderMap(string[] args)
        {
            if (args == null) return false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--render-map", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static int Run(string[] args)
        {
            string misArg = GetArg(args, "--render-map");
            string gameArg = GetArg(args, "--game");
            string outArg = GetArg(args, "--out");
            if (string.IsNullOrEmpty(misArg) || string.IsNullOrEmpty(gameArg) || string.IsNullOrEmpty(outArg))
            {
                Console.WriteLine("用法：TgsEdit.exe --render-map <任务.mis> --game <游戏目录> --out <png>");
                return 2;
            }

            string error;
            string gameDir = Path.GetFullPath(gameArg);
            GameDirectoryInfo game = GameLocator.Probe(gameDir, out error);
            if (game == null)
            {
                Console.WriteLine("游戏目录无法识别：" + (error ?? gameDir));
                return 2;
            }
            string misPath = Path.GetFullPath(misArg);
            MisFile mis = MisFile.Load(misPath, out error);
            if (mis == null)
            {
                Console.WriteLine("任务载入失败：" + error);
                return 2;
            }
            GameMapAssets assets = GameMapAssets.Create(game, mis, out error);
            if (assets == null)
            {
                Console.WriteLine("贴图资源载入失败：" + error);
                return 2;
            }

            var view = new HexMapView
            {
                Mis = mis,
                GameMode = true,
                GameAssets = assets,
                ShowCities = true,
                ShowUnits = true
            };
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size size = view.DesiredSize;
            if (size.Width <= 0 || size.Height <= 0)
            {
                Console.WriteLine("地图渲染尺寸非法：" + size);
                return 3;
            }
            view.Arrange(new Rect(0, 0, size.Width, size.Height));
            view.UpdateLayout();

            int width = (int)Math.Ceiling(size.Width);
            int height = (int)Math.Ceiling(size.Height);
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(view);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));

            string outPath = Path.GetFullPath(outArg);
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }
            Console.WriteLine("RENDER-MAP OK " + mis.Title + " " + width + "x" + height + " -> " + outPath);
            return 0;
        }

        private static string GetArg(string[] args, string name)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
        }
    }
}