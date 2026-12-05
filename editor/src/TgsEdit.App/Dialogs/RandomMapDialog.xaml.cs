using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TgsEdit.Core;
using TgsEdit.Core.RandomMap;

namespace TgsEdit.App.Dialogs
{
    /// <summary>
    /// 随机地图对话框（随机地图生成方案 §8.2）。
    /// 字段：标题 / 文件名 / 海洋 / 我方城市 / 敌方城市 / 三段文本 / 初始兵力 / 种子；
    /// 没有：胜利条件、城市名输入、输出目录、地图尺寸。
    /// 生成前用与最终生成完全相同的参数跑一次「预览」并显示摘要；确认后写
    /// Mission\&lt;名&gt;.mis（已存在则拒绝，不备份、不覆盖）。
    /// </summary>
    public partial class RandomMapDialog : Window
    {
        private readonly MisFile _source;
        private readonly GameDirectoryInfo _game;
        private readonly RandomMapTemplates _templates;
        private readonly DispatcherTimer _previewTimer;
        private bool _suppress;

        /// <summary>成功后新任务的完整路径（供调用方刷新列表并打开）。</summary>
        public string GeneratedPath { get; private set; }

        /// <summary>成功后新任务的标题与实际种子。</summary>
        public string GeneratedTitle { get; private set; }
        public int GeneratedSeed { get; private set; }

        public RandomMapDialog(MisFile source, GameDirectoryInfo game)
        {
            InitializeComponent();
            _source = source;
            _game = game;
            _templates = RandomMapTemplates.Resolve(source);

            int seed = new Random().Next(1, 1000000);
            _suppress = true;
            SeedBox.Text = seed.ToString(CultureInfo.InvariantCulture);
            TitleBox.Text = "随机战役 " + seed;
            FileNameBox.Text = "Random_" + seed;
            OceanCheck.IsChecked = true;

            int playerCities, enemyCities;
            RandomMapTemplates.SuggestCityCounts(source, _templates, out playerCities, out enemyCities);
            PlayerCityBox.Text = playerCities.ToString(CultureInfo.InvariantCulture);
            EnemyCityBox.Text = enemyCities.ToString(CultureInfo.InvariantCulture);

            BriefBox.Text = source.Brief ?? string.Empty;
            VictoryBox.Text = source.Victory ?? string.Empty;
            DefeatBox.Text = source.Defeat ?? string.Empty;

            bool hasUnits = _templates.HasAnyUnitTemplate;
            UnitsCheck.IsChecked = hasUnits;
            UnitsCheck.IsEnabled = hasUnits;
            if (!hasUnits)
            {
                UnitsHintText.Text = "当前任务没有可复制的单位记录：初始兵力已禁用（不会伪造部队数据）。";
                UnitsHintText.Visibility = Visibility.Visible;
            }

            RuleText.Text =
                "固定规则（引擎决定，本工具不写胜利条件、不加 hook）：结束回合时判定——所有敌对阵营都“存活单位 0 且城市 0”才胜利；" +
                "我方单位/城市都为 0 判负。敌方城市也计入敌方存在：只杀光敌方单位、不处理敌城不会胜利。" +
                "独立任务胜利后返回标题/片头是正常收尾。";

            _suppress = false;
            UpdateByteCounters();

            _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            _previewTimer.Tick += delegate { _previewTimer.Stop(); UpdatePreview(); };

            foreach (TextBox box in new[]
                     {
                         TitleBox, FileNameBox, PlayerCityBox, EnemyCityBox, SeedBox,
                         BriefBox, VictoryBox, DefeatBox
                     })
            {
                box.TextChanged += Input_Changed;
            }
            OceanCheck.Checked += Input_Changed;
            OceanCheck.Unchecked += Input_Changed;
            UnitsCheck.Checked += Input_Changed;
            UnitsCheck.Unchecked += Input_Changed;

            Loaded += delegate { UpdatePreview(); };
            Closed += delegate { if (_previewTimer != null) _previewTimer.Stop(); };
        }

        // ================= 输入 / 预览 =================

        private void Input_Changed(object sender, RoutedEventArgs e)
        {
            UpdateByteCounters();
            if (_suppress || _previewTimer == null) return;
            _previewTimer.Stop();
            _previewTimer.Start();
        }

        private void Reroll_Click(object sender, RoutedEventArgs e)
        {
            int oldSeed;
            if (!int.TryParse((SeedBox.Text ?? string.Empty).Trim(), out oldSeed)) oldSeed = 0;
            int newSeed = new Random().Next(1, 1000000);

            _suppress = true;
            bool titleWasDefault = TitleBox.Text == "随机战役 " + oldSeed;
            bool fileWasDefault = FileNameBox.Text == "Random_" + oldSeed;
            SeedBox.Text = newSeed.ToString(CultureInfo.InvariantCulture);
            if (titleWasDefault) TitleBox.Text = "随机战役 " + newSeed;
            if (fileWasDefault) FileNameBox.Text = "Random_" + newSeed;
            _suppress = false;

            UpdateByteCounters();
            UpdatePreview();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            UpdatePreview();
        }

        private void UpdateByteCounters()
        {
            BriefBytes.Text = TextCodec.ByteCount(BriefBox.Text) + " / " + RandomMapGenerator.TextByteLimit + " B";
            VictoryBytes.Text = TextCodec.ByteCount(VictoryBox.Text) + " / " + RandomMapGenerator.TextByteLimit + " B";
            DefeatBytes.Text = TextCodec.ByteCount(DefeatBox.Text) + " / " + RandomMapGenerator.TextByteLimit + " B";
        }

        private RandomMapOptions BuildOptions(out string error)
        {
            error = null;
            var options = new RandomMapOptions
            {
                Title = TitleBox.Text ?? string.Empty,
                FileName = (FileNameBox.Text ?? string.Empty).Trim(),
                IncludeOcean = OceanCheck.IsChecked == true,
                Brief = BriefBox.Text ?? string.Empty,
                Victory = VictoryBox.Text ?? string.Empty,
                Defeat = DefeatBox.Text ?? string.Empty,
                IncludeStartingUnits = UnitsCheck.IsChecked == true
            };

            int playerCities;
            if (!int.TryParse((PlayerCityBox.Text ?? string.Empty).Trim(), out playerCities))
            {
                error = "「我方城市数量」必须是整数";
                return null;
            }
            int enemyCities;
            if (!int.TryParse((EnemyCityBox.Text ?? string.Empty).Trim(), out enemyCities))
            {
                error = "「敌方城市数量」必须是整数";
                return null;
            }
            int seed;
            if (!int.TryParse((SeedBox.Text ?? string.Empty).Trim(), out seed))
            {
                error = "「随机种子」必须是整数";
                return null;
            }
            options.PlayerCityCount = playerCities;
            options.EnemyCityCount = enemyCities;
            options.Seed = seed;

            string optionError;
            if (!RandomMapGenerator.ValidateOptions(_source, options, out optionError))
            {
                error = optionError;
                return null;
            }
            return options;
        }

        private void UpdatePreview()
        {
            UpdateByteCounters();

            string error;
            RandomMapOptions options = BuildOptions(out error);
            if (options == null)
            {
                ShowError(error);
                return;
            }

            RandomMapResult result;
            try
            {
                result = RandomMapGenerator.Generate(_source, options);
            }
            catch (Exception ex)
            {
                ShowError("预览生成失败：" + ex.GetType().Name + "：" + ex.Message);
                return;
            }

            string target = TargetPath(options.FileName);
            bool exists = target != null && File.Exists(target);

            if (!result.Success)
            {
                SummaryText.Text = BuildRuleSummary(options);
                ShowError(result.Error);
                return;
            }

            GenerateButton.IsEnabled = !exists;
            SummaryText.Text = BuildSummary(result, options, target, exists);
            ErrorText.Text = exists
                ? "Mission\\" + options.FileName + ".mis 已存在：不会覆盖已有任务，请换一个文件名。"
                : string.Empty;
        }

        private void ShowError(string error)
        {
            ErrorText.Text = error ?? "无法生成";
            GenerateButton.IsEnabled = false;
        }

        private string TargetPath(string fileName)
        {
            if (_game == null || string.IsNullOrEmpty(_game.MissionDir)) return null;
            return Path.Combine(_game.MissionDir, fileName + ".mis");
        }

        private string BuildSummary(RandomMapResult result, RandomMapOptions options, string target, bool exists)
        {
            double landPercent = result.LandRatio * 100.0;
            var lines = new System.Collections.Generic.List<string>();
            lines.Add("地图：" + result.W + " × " + result.H + "（沿用当前任务）");
            lines.Add("陆地 / 水域：约 " + landPercent.ToString("0", CultureInfo.InvariantCulture) + "% / " +
                      (100.0 - landPercent).ToString("0", CultureInfo.InvariantCulture) + "%");
            lines.Add("城市：我方 " + options.PlayerCityCount + " + 敌方 " + options.EnemyCityCount +
                      " = " + options.TotalCityCount);
            if (options.IncludeStartingUnits)
            {
                lines.Add("预计单位：" + result.GeneratedUnitCount + "（包含初始兵力）");
            }
            else
            {
                lines.Add("预计单位：0（未包含初始兵力）");
            }
            if (result.SampleCityNames != null && result.SampleCityNames.Length > 0)
            {
                lines.Add("城市名示例：" + string.Join("、", result.SampleCityNames));
            }
            lines.Add("模板来源：" + result.TemplateNote);
            lines.Add("输出：Mission\\" + options.FileName + ".mis" + (exists ? "（已存在！）" : "（新文件）"));
            if (result.Warnings != null && result.Warnings.Length > 0)
            {
                lines.Add("");
                for (int i = 0; i < result.Warnings.Length && i < 4; i++)
                {
                    lines.Add("提示：" + result.Warnings[i]);
                }
            }
            lines.Add("");
            lines.Add(BuildRuleSummary(options));
            return string.Join("\n", lines.ToArray());
        }

        private static string BuildRuleSummary(RandomMapOptions options)
        {
            if (options.EnemyCityCount == 0)
            {
                return "胜负规则（引擎固定，不可修改）：\n" +
                       "· 敌方城市数量 = 0 → 消灭全部敌方单位，结束回合后胜利；\n" +
                       "· 我方单位/城市不能同时为 0，否则结束回合会失败。";
            }
            return "胜负规则（引擎固定，不可修改）：\n" +
                   "· 敌方城市数量 = " + options.EnemyCityCount + "（>0）→ 必须占领全部敌方城市（并处理敌方单位）才会胜利；\n" +
                   "· 只杀光敌方单位、不处理敌城不会胜利；\n" +
                   "· 我方单位/城市不能同时为 0，否则结束回合会失败。";
        }

        // ================= 生成 / 写盘 =================

        private void Generate_Click(object sender, RoutedEventArgs e)
        {
            string error;
            RandomMapOptions options = BuildOptions(out error);
            if (options == null)
            {
                ShowError(error);
                return;
            }

            string target = TargetPath(options.FileName);
            if (string.IsNullOrEmpty(target))
            {
                ShowError("游戏目录未识别，无法确定 Mission\\ 路径");
                return;
            }
            if (File.Exists(target))
            {
                ShowError("Mission\\" + options.FileName + ".mis 已存在：不会覆盖已有任务，请换一个文件名。");
                return;
            }

            RandomMapResult result;
            try
            {
                result = RandomMapGenerator.Generate(_source, options);
            }
            catch (Exception ex)
            {
                ShowError("生成失败：" + ex.GetType().Name + "：" + ex.Message);
                return;
            }
            if (!result.Success)
            {
                SummaryText.Text = BuildRuleSummary(options);
                ShowError(result.Error);
                return;
            }

            byte[] bytes = result.NewMisBytes;
            WriteOutcome outcome = FileIo.WriteAtomic(_game.RootPath, target, bytes, delegate(string tmp)
            {
                string loadError;
                MisFile check = MisFile.Load(tmp, out loadError);
                return check != null && check.Build().SequenceEqual(bytes);
            });
            if (!outcome.Ok)
            {
                ShowError("写入失败：" + outcome.Message);
                return;
            }

            string readError;
            MisFile after = MisFile.Load(target, out readError);
            if (after == null)
            {
                ShowError("写入后重读校验失败：" + readError);
                return;
            }

            GeneratedPath = target;
            GeneratedTitle = options.Title;
            GeneratedSeed = result.Seed;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                e.Handled = true;
            }
        }
    }
}