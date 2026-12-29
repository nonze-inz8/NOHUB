using System.Linq;
using System.Windows;
using System.Windows.Input;
using NOHub.Scanner;

namespace NOHub
{
    public partial class ScanResultDialog : Window
    {
        public bool UserChoseSkip { get; private set; }

        public ScanResultDialog(string message, ScanReport report, bool allowSkip = false)
        {
            InitializeComponent();
            SubtitleText.Text = message;
            if (report != null)
            {
                ViolationsList.ItemsSource = report.Violations
                    .Select(v => new
                    {
                        v.Rule,
                        Target = !string.IsNullOrWhiteSpace(v.File) ? v.File : v.Target,
                        v.Detail
                    })
                    .ToList();
            }
            if (allowSkip)
                SkipBtn.Visibility = Visibility.Visible;
        }

        private void Skip_Click(object sender, RoutedEventArgs e) { UserChoseSkip = true; Close(); }
        private void Close_Click(object sender, RoutedEventArgs e) => Close();
        private void Window_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
    }
}
