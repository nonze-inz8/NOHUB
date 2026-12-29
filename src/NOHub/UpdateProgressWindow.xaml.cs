using System;
using System.Windows;

namespace NOHub
{
    public partial class UpdateProgressWindow : Window
    {
        public UpdateProgressWindow(string targetTag)
        {
            InitializeComponent();
            VersionSubtitle.Text = string.IsNullOrWhiteSpace(targetTag)
                ? "Updating NOHub…"
                : $"Updating to {targetTag}…";
        }

        public void UpdateProgress(int percent, string label)
        {
            int clamped = Math.Clamp(percent, 0, 100);
            PercentText.Text = $"{clamped}%";
            if (!string.IsNullOrWhiteSpace(label))
                StatusLabel.Text = label;

            double trackW = TrackBorder.ActualWidth > 2 ? TrackBorder.ActualWidth - 2 : 324;
            FillBar.Width = trackW * (clamped / 100.0);
        }
    }
}
