using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Input;
using GuluPet.Core;
using GuluPet.Files;

namespace GuluPet.UI
{
    public partial class OrganizePreviewWindow : Window
    {
        private readonly OrganizerService.Plan _plan;
        public OrganizeBatch Result { get; private set; }

        public class Row
        {
            public string Name { get; set; }
            public string From { get; set; }
            public string Category { get; set; }
        }

        public OrganizePreviewWindow(OrganizerService.Plan plan)
        {
            InitializeComponent();
            _plan = plan;
            Chrome.SetupFloating(this);
            Topmost = true;
            Loaded += (s, e) => Chrome.CenterOnPrimary(this);

            var rows = new List<Row>();
            foreach (var m in plan.Moves)
            {
                rows.Add(new Row
                {
                    Name = Path.GetFileName(m.From),
                    From = Shorten(m.From),
                    Category = m.Category
                });
            }
            MoveList.ItemsSource = rows;

            var parts = new List<string>();
            foreach (var kv in plan.ByCategory) parts.Add(kv.Key + " " + kv.Value);

            if (plan.Moves.Count == 0)
            {
                SummaryText.Text = "桌面已经很整洁了，没有需要整理的文件。";
                CategoryText.Text = "—";
                ConfirmButton.IsEnabled = false;
                ConfirmButton.Content = "没有可整理的文件";
            }
            else
            {
                SummaryText.Text = "共 " + plan.Moves.Count + " 个文件 · " + Interop.WindowFx.HumanSize(plan.TotalBytes) +
                                   (plan.Skipped > 0 ? " · 跳过 " + plan.Skipped + " 个受保护项" : "");
                CategoryText.Text = string.Join("　", parts.ToArray());
            }
            TargetText.Text = "目标目录：" + plan.TargetRoot;
        }

        private static string Shorten(string path)
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (dir != null && dir.Length > 46) dir = "…" + dir.Substring(dir.Length - 44);
                return dir;
            }
            catch { return path; }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Result = App.Organizer.Execute(_plan);
            }
            catch (Exception ex)
            {
                Log.Error("执行整理失败", ex);
            }
            DialogResult = true;
            Close();
        }
    }
}
