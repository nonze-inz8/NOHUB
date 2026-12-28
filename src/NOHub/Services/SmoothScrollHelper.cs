using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NOHub.Services
{
    public static class SmoothScrollHelper
    {
        private sealed class State
        {
            public readonly ScrollViewer Viewer;
            public double TargetOffset;
            public bool IsAnimating;

            public State(ScrollViewer viewer)
            {
                Viewer = viewer;
                TargetOffset = viewer.VerticalOffset;
            }
        }

        // ConditionalWeakTable ensures closed dialogs (ModDetailDialog, UpdatesAvailableDialog) can be garbage-collected immediately.
        private static readonly ConditionalWeakTable<ScrollViewer, State> States = new();

        public static void Attach(ScrollViewer viewer)
        {
            if (viewer == null || States.TryGetValue(viewer, out _)) return;
            var state = new State(viewer);
            States.Add(viewer, state);

            viewer.PreviewMouseWheel += (s, e) =>
            {
                if (e.Handled || viewer.ScrollableHeight <= 0) return;

                if (!state.IsAnimating)
                    state.TargetOffset = viewer.VerticalOffset;

                double step = -e.Delta * 0.45;
                state.TargetOffset = Math.Clamp(state.TargetOffset + step, 0, viewer.ScrollableHeight);
                e.Handled = true;

                if (!state.IsAnimating)
                {
                    state.IsAnimating = true;
                    CompositionTarget.Rendering += OnRender;
                }
            };

            viewer.ScrollChanged += (s, e) =>
            {
                if (!state.IsAnimating && Math.Abs(e.VerticalChange) > 0)
                    state.TargetOffset = viewer.VerticalOffset;
            };

            viewer.Unloaded += (s, e) => Stop(state);

            void OnRender(object sender, EventArgs args)
            {
                if (!viewer.IsVisible || viewer.ScrollableHeight <= 0)
                {
                    Stop(state);
                    return;
                }

                state.TargetOffset = Math.Clamp(state.TargetOffset, 0, viewer.ScrollableHeight);
                double current = viewer.VerticalOffset;
                double diff = state.TargetOffset - current;
                if (Math.Abs(diff) < 0.6)
                {
                    viewer.ScrollToVerticalOffset(state.TargetOffset);
                    Stop(state);
                    return;
                }
                viewer.ScrollToVerticalOffset(current + diff * 0.22);
            }

            void Stop(State st)
            {
                if (!st.IsAnimating) return;
                st.IsAnimating = false;
                CompositionTarget.Rendering -= OnRender;
            }
        }
    }
}
