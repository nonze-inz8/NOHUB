using System.Windows;
using System.Windows.Input;
using NOHub.Scanner;

namespace NOHub
{
    public partial class ScanResultDialog : Window
    {
        public ScanResultDialog(string message, ScanReport report)
        {
            InitializeComponent();
            SubtitleText.Text = message;
            if (report != null)
                ViolationsList.ItemsSource = report.Violations;
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
        private void Window_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
    }
}
