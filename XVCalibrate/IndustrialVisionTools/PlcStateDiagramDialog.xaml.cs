using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CalibOperatorCLI_Example
{
    public partial class PlcStateDiagramDialog : Window
    {
        private const double NodeW = 124;
        private const double NodeH = 48;
        private const double NodeGap = 28;
        private const double PadX = 28;
        private const double PadTop = 72;   // HostNotified→Connected 回环弧线
        private const double PadBot = 28;
        private const double MainRowY = PadTop + NodeH / 2;
        private const double FaultRowGap = 88;

        private static readonly SolidColorBrush NodeIdle = new(Color.FromRgb(0x2D, 0x2D, 0x30));
        private static readonly SolidColorBrush NodeSelected = new(Color.FromRgb(0x0E, 0x63, 0x9C));
        private static readonly SolidColorBrush NodeStroke = new(Color.FromRgb(0x6E, 0x6E, 0x6E));
        private static readonly SolidColorBrush NodeStrokeSel = new(Color.FromRgb(0x4F, 0xC1, 0xFF));
        private static readonly SolidColorBrush EdgeBrush = new(Color.FromRgb(0x70, 0x70, 0x70));
        private static readonly SolidColorBrush FaultFill = new(Color.FromRgb(0x5A, 0x1D, 0x1D));

        private static readonly PlcFlowState[] MainChain =
        {
            PlcFlowState.Disconnected,
            PlcFlowState.Connected,
            PlcFlowState.TrajectorySent,
            PlcFlowState.WaitingWeld,
            PlcFlowState.WeldDone,
            PlcFlowState.HostNotified,
        };

        private readonly Dictionary<PlcFlowState, Border> _nodeVisuals = new();
        private readonly HashSet<PlcFlowState> _selected = new();
        private bool _building;

        public string AcceptedStatesSerialized { get; private set; } = "";

        public PlcStateDiagramDialog(string? currentAcceptedSerialized)
        {
            InitializeComponent();
            foreach (var s in FlowPlcStateContext.ParseAcceptedStates(currentAcceptedSerialized))
                _selected.Add(s);
            Loaded += (_, _) => BuildDiagram();
            DiagramScroll.SizeChanged += (_, _) => BuildDiagram();
            RefreshSelectionText();
        }

        private void BuildDiagram()
        {
            if (_building)
                return;
            _building = true;
            try
            {
                DiagramCanvas.Children.Clear();
                _nodeVisuals.Clear();

                int n = MainChain.Length;
                double contentW = PadX * 2 + n * NodeW + (n - 1) * NodeGap;
                double faultY = MainRowY + FaultRowGap;
                double contentH = faultY + NodeH / 2 + PadBot;

                // 至少铺满可视区，避免空白过窄时节点贴边
                double viewW = DiagramScroll.ViewportWidth > 40
                    ? DiagramScroll.ViewportWidth
                    : Math.Max(ActualWidth - 40, contentW);
                double viewH = DiagramScroll.ViewportHeight > 40
                    ? DiagramScroll.ViewportHeight
                    : Math.Max(ActualHeight - 160, contentH);
                contentW = Math.Max(contentW, viewW - 8);
                contentH = Math.Max(contentH, viewH - 8);

                DiagramCanvas.Width = contentW;
                DiagramCanvas.Height = contentH;

                // 主链在内容宽度内均分（保留左右边距）
                double usable = contentW - PadX * 2 - NodeW;
                double step = n > 1 ? usable / (n - 1) : 0;
                var layout = new Dictionary<PlcFlowState, Point>();
                for (int i = 0; i < n; i++)
                {
                    double cx = PadX + NodeW / 2 + i * step;
                    layout[MainChain[i]] = new Point(cx, MainRowY);
                }

                // Fault 居中于 Connected↔TrajectorySent 一带
                double faultX = (layout[PlcFlowState.Connected].X + layout[PlcFlowState.TrajectorySent].X) / 2;
                layout[PlcFlowState.Fault] = new Point(faultX, faultY);

                foreach (var (from, to) in FlowPlcStateContext.CanonicalTransitions)
                {
                    if (!layout.TryGetValue(from, out var a) || !layout.TryGetValue(to, out var b))
                        continue;
                    DrawEdge(a, b, from == PlcFlowState.HostNotified && to == PlcFlowState.Connected);
                }

                DrawEdge(layout[PlcFlowState.Connected], layout[PlcFlowState.Fault], backEdge: false, dashed: true);

                foreach (var kv in layout)
                    AddStateNode(kv.Key, kv.Value);
            }
            finally
            {
                _building = false;
            }
        }

        private void DrawEdge(Point from, Point to, bool backEdge = false, bool dashed = false)
        {
            double nodeHalfW = NodeW / 2;
            double nodeHalfH = NodeH / 2;
            double x1 = from.X + nodeHalfW;
            double y1 = from.Y;
            double x2 = to.X - nodeHalfW;
            double y2 = to.Y;
            if (backEdge)
            {
                x1 = from.X;
                y1 = from.Y - nodeHalfH;
                x2 = to.X;
                y2 = to.Y - nodeHalfH;
                var path = new Path
                {
                    Stroke = EdgeBrush,
                    StrokeThickness = 1.5,
                    Data = Geometry.Parse(
                        $"M {x1},{y1} C {x1},{y1 - 56} {x2},{y2 - 56} {x2},{y2}")
                };
                DiagramCanvas.Children.Add(path);
                return;
            }

            var line = new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = EdgeBrush,
                StrokeThickness = 1.5
            };
            if (dashed)
                line.StrokeDashArray = new DoubleCollection { 4, 3 };
            DiagramCanvas.Children.Add(line);

            double ang = Math.Atan2(y2 - y1, x2 - x1);
            var arrow = new Polygon
            {
                Fill = EdgeBrush,
                Points = new PointCollection
                {
                    new Point(x2, y2),
                    new Point(x2 - 8 * Math.Cos(ang - 0.4), y2 - 8 * Math.Sin(ang - 0.4)),
                    new Point(x2 - 8 * Math.Cos(ang + 0.4), y2 - 8 * Math.Sin(ang + 0.4)),
                }
            };
            DiagramCanvas.Children.Add(arrow);
        }

        private void AddStateNode(PlcFlowState state, Point center)
        {
            bool selected = _selected.Contains(state);
            bool isFault = state == PlcFlowState.Fault;
            var border = new Border
            {
                Width = NodeW,
                Height = NodeH,
                CornerRadius = new CornerRadius(6),
                Background = selected
                    ? (isFault ? FaultFill : NodeSelected)
                    : (isFault ? new SolidColorBrush(Color.FromRgb(0x3A, 0x22, 0x22)) : NodeIdle),
                BorderBrush = selected ? NodeStrokeSel : NodeStroke,
                BorderThickness = new Thickness(selected ? 2 : 1),
                Cursor = Cursors.Hand,
                Tag = state,
                ToolTip = $"{state} — {FlowPlcStateContext.DisplayName(state)}"
            };

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
            stack.Children.Add(new TextBlock
            {
                Text = state.ToString(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = state == PlcFlowState.TrajectorySent || state == PlcFlowState.HostNotified ? 10 : 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Brushes.White
            });
            stack.Children.Add(new TextBlock
            {
                Text = FlowPlcStateContext.DisplayName(state)
                       + (state == PlcFlowState.Disconnected ? " ·初态" : ""),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0))
            });
            border.Child = stack;
            border.MouseLeftButtonUp += (_, e) =>
            {
                Toggle(state);
                e.Handled = true;
            };

            Canvas.SetLeft(border, center.X - NodeW / 2);
            Canvas.SetTop(border, center.Y - NodeH / 2);
            DiagramCanvas.Children.Add(border);
            _nodeVisuals[state] = border;
        }

        private void Toggle(PlcFlowState state)
        {
            if (!_selected.Add(state))
                _selected.Remove(state);
            BuildDiagram();
            RefreshSelectionText();
        }

        private void RefreshSelectionText()
        {
            TxtSelection.Text = "已选: " + FlowPlcStateContext.FormatAcceptedSummary(_selected);
        }

        private void BtnClear_Click(object sender, RoutedEventArgs e)
        {
            _selected.Clear();
            BuildDiagram();
            RefreshSelectionText();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            AcceptedStatesSerialized = FlowPlcStateContext.SerializeAcceptedStates(_selected);
            DialogResult = true;
            Close();
        }
    }
}
