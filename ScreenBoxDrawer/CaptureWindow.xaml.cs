using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using MediaBrush = System.Windows.Media.Brush;
using MediaPen = System.Windows.Media.Pen;
using WpfEllipse = System.Windows.Shapes.Ellipse;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfLine = System.Windows.Shapes.Line;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPath = System.Windows.Shapes.Path;
using WpfPolyline = System.Windows.Shapes.Polyline;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfTextBlock = System.Windows.Controls.TextBlock;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfButton = System.Windows.Controls.Button;
using FormsSaveFileDialog = System.Windows.Forms.SaveFileDialog;
using WpfImage = System.Windows.Controls.Image;
using WicBitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

namespace ScreenBoxDrawer
{
    public partial class CaptureWindow : Window
    {
        private readonly BitmapSource _desktopImage;
        private readonly DrawingRectangle _screenBounds;
        private readonly int _imagePixelWidth;
        private readonly int _imagePixelHeight;
        private System.Windows.Point _dragStart;
        private DrawingPoint _dragStartPixel;
        private System.Windows.Rect _selection;
        private DrawingRectangle _selectionPixels;
        private Shape? _activeMarkup;
        private WpfTextBox? _activeTextBox;
        private WpfTextBlock? _editingTextBlock;
        private UIElement? _selectedMarkup;
        private bool _isSelecting;
        private bool _isMarking;
        private bool _isMoving;
        private bool _isRecognizingText;
        private System.Windows.Point _moveStart;
        private System.Windows.Point _moveLast;
        private System.Windows.Point _moveOriginalPosition;
        private CapturePhase _phase = CapturePhase.Select;
        private CaptureMarkupTool _markupTool = CaptureMarkupTool.Line;
        private double _drawingThickness = 3;
        private double _textFontSize = 16;
        private System.Windows.Media.Color _captureColor =
            System.Windows.Media.Colors.Red;
        private readonly string _captureSaveFolder;
        private readonly string _ocrLanguageTag;
        private string? _lastSavedPath;
        private readonly List<CaptureHistoryEntry> _undoHistory = new();
        private readonly List<CaptureHistoryEntry> _redoHistory = new();


        public CaptureWindow(AppSettings settings)
        {
            InitializeComponent();
            _captureSaveFolder =
                string.IsNullOrWhiteSpace(settings.CaptureSaveFolder)
                    ? Environment.GetFolderPath(
                        Environment.SpecialFolder.MyPictures)
                    : settings.CaptureSaveFolder;
            _ocrLanguageTag = settings.CaptureOcrLanguageTag ?? string.Empty;
            Toolbar.LineRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Line);
            Toolbar.ArrowRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Arrow);
            Toolbar.BoxRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Box);
            Toolbar.CircleRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Circle);
            Toolbar.BrushRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Brush);
            Toolbar.MosaicRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Mosaic);
            Toolbar.TextRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Text);
            Toolbar.OcrRequested += RunOcrAsync;
            Toolbar.SelectRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Select);
            Toolbar.MoveRequested += (_, _) => SetMarkupTool(CaptureMarkupTool.Move);
            Toolbar.DeleteRequested += DeleteSelectedMarkup;
            Toolbar.UndoRequested += UndoMarkup;
            Toolbar.RedoRequested += RedoMarkup;
            Toolbar.CopyRequested += CopyButton_Click;
            Toolbar.SaveRequested += SaveButton_Click;
            Toolbar.SaveAsRequested += SaveAsButton_Click;
            Toolbar.CloseRequested += CloseButton_Click;
            Toolbar.FinishRequested += FinishButton_Click;
            Toolbar.ThicknessChanged += (_, args) =>
            {
                _drawingThickness = args.Thickness;
                ApplyThicknessToSelectedMarkup(args.Thickness);
                Toolbar.StatusText = $"Drawing thickness: {args.Thickness:0}";
            };
            Toolbar.FontSizeMenuRequested += ToggleFontSizeMenu;
            Toolbar.FontSizeChanged += (_, args) =>
            {
                _textFontSize = args.FontSize;
                if (_activeTextBox != null)
                    _activeTextBox.FontSize = args.FontSize;
                ApplyFontSizeToSelectedMarkup(args.FontSize);
                Toolbar.StatusText = $"Text size: {args.FontSize:0} pt";
            };
            Toolbar.ColorChanged += (_, args) =>
            {
                _captureColor = args.Color;
                if (_activeTextBox != null)
                    _activeTextBox.Foreground =
                        new SolidColorBrush(args.Color);
                ApplyColorToSelectedMarkup(args.Color);
                Toolbar.StatusText = "Color changed";
            };
            (_desktopImage, _screenBounds) = CaptureDesktop();
            _imagePixelWidth = _desktopImage.PixelWidth;
            _imagePixelHeight = _desktopImage.PixelHeight;
            ScreenshotImage.Source = _desktopImage;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            new WindowInteropHelper(this).EnsureHandle();
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            UpdateLayout();
            Activate();
            Topmost = true;
            NativeMethods.SetForegroundWindow(
                new WindowInteropHelper(this).Handle);
            Focus();
            Keyboard.Focus(this);
            UpdateSelectionVisual(new System.Windows.Rect());
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            RootGrid.ReleaseMouseCapture();
        }

        private void RootGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (FontSizeMenu.Visibility == Visibility.Visible &&
                !IsFontSizeMenuSource(e.OriginalSource as DependencyObject))
            {
                FontSizeMenu.Visibility = Visibility.Collapsed;
            }

            if (IsToolbarSource(e.OriginalSource as DependencyObject))
                return;

            if (IsActiveTextEntrySource(e.OriginalSource as DependencyObject))
                return;

            if (_phase == CapturePhase.Select)
            {
                _dragStart = ClampToWindow(e.GetPosition(RootGrid));
                _dragStartPixel = GetCursorPosition();
                _isSelecting = true;
                RootGrid.CaptureMouse();
                UpdateSelectionVisual(CreateBounds(_dragStart, _dragStart));
            }
            else if (_markupTool == CaptureMarkupTool.Select ||
                     _markupTool == CaptureMarkupTool.Move)
            {
                HandleSelectionPointerDown(e);
            }
            else if (_markupTool != CaptureMarkupTool.None)
            {
                _dragStart = ClampToSelection(e.GetPosition(RootGrid));
                if (_markupTool == CaptureMarkupTool.Text)
                {
                    BeginTextEntry(_dragStart);
                    e.Handled = true;
                    return;
                }

                _isMarking = true;
                _activeMarkup = CreateMarkup(_dragStart);
                MarkupCanvas.Children.Add(_activeMarkup);
                if (_activeMarkup is WpfPolyline brush)
                    brush.Points.Add(_dragStart);
                RootGrid.CaptureMouse();
            }

            e.Handled = true;
        }

        private void RootGrid_MouseMove(object sender, WpfMouseEventArgs e)
        {
            if (_isSelecting)
            {
                UpdateSelectionVisual(CreateBounds(
                    _dragStart,
                    ClampToWindow(e.GetPosition(RootGrid))));
            }
            else if (_isMoving && _selectedMarkup != null)
            {
                var point = ClampToSelection(e.GetPosition(RootGrid));
                var deltaX = point.X - _moveLast.X;
                var deltaY = point.Y - _moveLast.Y;
                if (Math.Abs(deltaX) >= 0.1 || Math.Abs(deltaY) >= 0.1)
                {
                    MoveSelectedMarkupBy(deltaX, deltaY);
                    _moveLast = point;
                }
            }
            else if (_isMarking && _activeMarkup != null)
            {
                var end = ClampToSelection(e.GetPosition(RootGrid));
                if (_activeMarkup is WpfPolyline brush)
                {
                    if (brush.Points.Count == 0 ||
                        Distance(brush.Points[^1], end) >= 1)
                    {
                        brush.Points.Add(end);
                    }
                }
                else
                {
                    UpdateMarkup(_activeMarkup, _dragStart, end);
                }
            }
        }

        private void RootGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_isSelecting)
            {
                _isSelecting = false;
                RootGrid.ReleaseMouseCapture();
                UpdateSelectionVisual(CreateBounds(
                    _dragStart,
                    ClampToWindow(e.GetPosition(RootGrid))));
                _selectionPixels = CreateSourcePixelBounds(
                    _dragStartPixel,
                    GetCursorPosition());
                CompleteSelection();
            }
            else if (_isMoving && _selectedMarkup != null)
            {
                _isMoving = false;
                RootGrid.ReleaseMouseCapture();

                var currentPosition = GetMarkupPosition(_selectedMarkup);
                if (Distance(_moveOriginalPosition, currentPosition) >= 0.5)
                {
                    PushUndoHistory(new CaptureMoveHistoryEntry(
                        _selectedMarkup,
                        _moveOriginalPosition,
                        currentPosition));
                    UpdateHistoryButtons();
                    Toolbar.StatusText = "Moved markup";
                }
                UpdateMarkupSelectionVisual();
            }
            else if (_isMarking && _activeMarkup != null)
            {
                _isMarking = false;
                RootGrid.ReleaseMouseCapture();
                var end = ClampToSelection(e.GetPosition(RootGrid));
                if (_activeMarkup is WpfPolyline brush)
                {
                    if (brush.Points.Count == 0 ||
                        Distance(brush.Points[^1], end) >= 1)
                    {
                        brush.Points.Add(end);
                    }
                }
                else
                {
                    UpdateMarkup(_activeMarkup, _dragStart, end);
                }

                if (IsDegenerateMarkup(_activeMarkup, end))
                    MarkupCanvas.Children.Remove(_activeMarkup);
                else if (_markupTool == CaptureMarkupTool.Mosaic &&
                         _activeMarkup is WpfRectangle mosaicPreview)
                {
                    var mosaicRect = new System.Windows.Rect(
                        Canvas.GetLeft(mosaicPreview),
                        Canvas.GetTop(mosaicPreview),
                        mosaicPreview.Width,
                        mosaicPreview.Height);
                    MarkupCanvas.Children.Remove(mosaicPreview);
                    var mosaicImage = CreateMosaicImage(mosaicRect);
                    MarkupCanvas.Children.Add(mosaicImage);
                    PushUndoHistory(new CaptureAddHistoryEntry(
                        mosaicImage,
                        MarkupCanvas.Children.Count - 1));
                }
                else
                {
                    PushUndoHistory(new CaptureAddHistoryEntry(
                        _activeMarkup,
                        MarkupCanvas.Children.IndexOf(_activeMarkup)));
                }
                UpdateHistoryButtons();
                _activeMarkup = null;
            }

            e.Handled = true;
        }

        private void CompleteSelection()
        {
            if (_selection.Width < 4 || _selection.Height < 4)
            {
                UpdateSelectionVisual(new System.Windows.Rect());
                return;
            }

            var sourceRect = _selectionPixels;
            var croppedImage = new CroppedBitmap(
                _desktopImage,
                new Int32Rect(sourceRect.X, sourceRect.Y, sourceRect.Width, sourceRect.Height));
            croppedImage.Freeze();

            SelectedImage.Source = croppedImage;
            Canvas.SetLeft(SelectedImage, _selection.Left);
            Canvas.SetTop(SelectedImage, _selection.Top);
            SelectedImage.Width = _selection.Width;
            SelectedImage.Height = _selection.Height;
            SelectedImage.Visibility = Visibility.Visible;

            MarkupCanvas.Clip = new RectangleGeometry(_selection);
            SelectionBorder.Visibility = Visibility.Visible;
            Toolbar.Visibility = Visibility.Visible;
            Toolbar.StatusText = "Mark the captured image";
            _phase = CapturePhase.Mark;
            SetMarkupTool(CaptureMarkupTool.Line);
            PositionToolbar();
        }

        private Shape CreateMarkup(System.Windows.Point start)
        {
            var stroke = new SolidColorBrush(_captureColor);
            if (_markupTool == CaptureMarkupTool.Line)
            {
                return new WpfLine
                {
                    Stroke = stroke,
                    StrokeThickness = _drawingThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    X1 = start.X,
                    Y1 = start.Y,
                    X2 = start.X,
                    Y2 = start.Y
                };
            }

            if (_markupTool == CaptureMarkupTool.Arrow)
            {
                return new WpfPath
                {
                    Stroke = stroke,
                    Fill = stroke,
                    StrokeThickness = _drawingThickness,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = CreateArrowGeometry(start, start, _drawingThickness),
                    Tag = new ArrowMarkupData(start, start, _drawingThickness)
                };
            }

            if (_markupTool == CaptureMarkupTool.Box)
            {
                return new WpfRectangle
                {
                    Stroke = stroke,
                    StrokeThickness = _drawingThickness,
                    Fill = System.Windows.Media.Brushes.Transparent
                };
            }

            if (_markupTool == CaptureMarkupTool.Circle)
            {
                return new WpfEllipse
                {
                    Stroke = stroke,
                    StrokeThickness = _drawingThickness,
                    Fill = System.Windows.Media.Brushes.Transparent
                };
            }

            if (_markupTool == CaptureMarkupTool.Mosaic)
            {
                return new WpfRectangle
                {
                    Stroke = stroke,
                    StrokeThickness = _drawingThickness,
                    Fill = System.Windows.Media.Brushes.Transparent
                };
            }

            var brushStroke = new WpfPolyline
            {
                Stroke = stroke,
                StrokeThickness = _drawingThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = System.Windows.Media.Brushes.Transparent
            };
            return brushStroke;
        }

        private static Geometry CreateArrowGeometry(
            System.Windows.Point start,
            System.Windows.Point end,
            double thickness)
        {
            var deltaX = end.X - start.X;
            var deltaY = end.Y - start.Y;
            var length = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
            if (length < 0.001)
                return Geometry.Empty;

            var unitX = deltaX / length;
            var unitY = deltaY / length;
            var normalX = -unitY;
            var normalY = unitX;
            var headLength = Math.Clamp(thickness * 4, 10, 24);
            headLength = Math.Min(headLength, length * 0.45);
            if (headLength < 1)
                headLength = 1;

            var basePoint = new System.Windows.Point(
                end.X - unitX * headLength,
                end.Y - unitY * headLength);
            var wingOffset = headLength * 0.48;
            var wingOne = new System.Windows.Point(
                basePoint.X + normalX * wingOffset,
                basePoint.Y + normalY * wingOffset);
            var wingTwo = new System.Windows.Point(
                basePoint.X - normalX * wingOffset,
                basePoint.Y - normalY * wingOffset);

            var group = new GeometryGroup();
            group.Children.Add(new LineGeometry(start, end));

            var figure = new PathFigure
            {
                StartPoint = end,
                IsClosed = true,
                IsFilled = true
            };
            figure.Segments.Add(new LineSegment(wingOne, true));
            figure.Segments.Add(new LineSegment(wingTwo, true));
            group.Children.Add(new PathGeometry(
                new[] { figure },
                FillRule.Nonzero,
                null));
            return group;
        }

        private static double Distance(
            System.Windows.Point first,
            System.Windows.Point second)
        {
            var deltaX = second.X - first.X;
            var deltaY = second.Y - first.Y;
            return Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        }

        private WpfImage CreateMosaicImage(System.Windows.Rect displayRect)
        {
            var scaleX = _selectionPixels.Width / _selection.Width;
            var scaleY = _selectionPixels.Height / _selection.Height;
            var sourceLeft = (int)Math.Clamp(
                (displayRect.Left - _selection.Left) * scaleX,
                0,
                _selectionPixels.Width - 1);
            var sourceTop = (int)Math.Clamp(
                (displayRect.Top - _selection.Top) * scaleY,
                0,
                _selectionPixels.Height - 1);
            var sourceRight = (int)Math.Clamp(
                (displayRect.Right - _selection.Left) * scaleX,
                sourceLeft + 1,
                _selectionPixels.Width);
            var sourceBottom = (int)Math.Clamp(
                (displayRect.Bottom - _selection.Top) * scaleY,
                sourceTop + 1,
                _selectionPixels.Height);

            var pixelWidth = Math.Max(1, sourceRight - sourceLeft);
            var pixelHeight = Math.Max(1, sourceBottom - sourceTop);
            var blockSize = Math.Max(
                6,
                (int)Math.Round(
                    _drawingThickness <= 3
                        ? 10
                        : _drawingThickness * 3));

            var croppedSource = new CroppedBitmap(
                _desktopImage,
                new Int32Rect(
                    _selectionPixels.X + sourceLeft,
                    _selectionPixels.Y + sourceTop,
                    pixelWidth,
                    pixelHeight));
            var convertedSource = new FormatConvertedBitmap(
                croppedSource,
                PixelFormats.Bgra32,
                null,
                0);
            var sourceStride = pixelWidth * 4;
            var sourcePixels = new byte[sourceStride * pixelHeight];
            convertedSource.CopyPixels(
                new Int32Rect(0, 0, pixelWidth, pixelHeight),
                sourcePixels,
                sourceStride,
                0);

            var mosaicPixels = new byte[sourcePixels.Length];
            Array.Copy(sourcePixels, mosaicPixels, sourcePixels.Length);
            for (var blockY = 0; blockY < pixelHeight; blockY += blockSize)
            {
                for (var blockX = 0; blockX < pixelWidth; blockX += blockSize)
                {
                    var blockWidth = Math.Min(blockSize, pixelWidth - blockX);
                    var blockHeight = Math.Min(blockSize, pixelHeight - blockY);
                    ulong blue = 0;
                    ulong green = 0;
                    ulong red = 0;
                    ulong alpha = 0;

                    for (var y = blockY; y < blockY + blockHeight; y++)
                    {
                        for (var x = blockX; x < blockX + blockWidth; x++)
                        {
                            var sourceOffset = y * sourceStride + x * 4;
                            blue += sourcePixels[sourceOffset];
                            green += sourcePixels[sourceOffset + 1];
                            red += sourcePixels[sourceOffset + 2];
                            alpha += sourcePixels[sourceOffset + 3];
                        }
                    }

                    var sampleCount = (ulong)(blockWidth * blockHeight);
                    var blockBlue = (byte)(blue / sampleCount);
                    var blockGreen = (byte)(green / sampleCount);
                    var blockRed = (byte)(red / sampleCount);
                    var blockAlpha = (byte)(alpha / sampleCount);
                    for (var y = blockY; y < blockY + blockHeight; y++)
                    {
                        for (var x = blockX; x < blockX + blockWidth; x++)
                        {
                            var targetOffset = y * sourceStride + x * 4;
                            mosaicPixels[targetOffset] = blockBlue;
                            mosaicPixels[targetOffset + 1] = blockGreen;
                            mosaicPixels[targetOffset + 2] = blockRed;
                            mosaicPixels[targetOffset + 3] = blockAlpha;
                        }
                    }
                }
            }

            var mosaicTarget = new WriteableBitmap(
                pixelWidth,
                pixelHeight,
                96,
                96,
                PixelFormats.Bgra32,
                null);
            mosaicTarget.WritePixels(
                new Int32Rect(0, 0, pixelWidth, pixelHeight),
                mosaicPixels,
                sourceStride,
                0);

            var image = new WpfImage
            {
                Source = mosaicTarget,
                Width = displayRect.Width,
                Height = displayRect.Height,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(
                image,
                BitmapScalingMode.NearestNeighbor);
            Canvas.SetLeft(image, displayRect.Left);
            Canvas.SetTop(image, displayRect.Top);
            return image;
        }

        private void UpdateMarkup(
            Shape markup,
            System.Windows.Point start,
            System.Windows.Point end)
        {
            if (markup is WpfLine line)
            {
                line.X1 = start.X;
                line.Y1 = start.Y;
                line.X2 = end.X;
                line.Y2 = end.Y;
                return;
            }

            if (markup is WpfPath arrow)
            {
                arrow.Data = CreateArrowGeometry(start, end, _drawingThickness);
                arrow.Tag = new ArrowMarkupData(
                    start,
                    end,
                    _drawingThickness);
                return;
            }

            if (markup is WpfPolyline brush)
            {
                if (!brush.Points.Contains(end))
                    brush.Points.Add(end);
                return;
            }

            var left = Math.Min(start.X, end.X);
            var top = Math.Min(start.Y, end.Y);
            Canvas.SetLeft(markup, left);
            Canvas.SetTop(markup, top);
            markup.Width = Math.Abs(start.X - end.X);
            markup.Height = Math.Abs(start.Y - end.Y);
        }

        private bool IsDegenerateMarkup(Shape markup, System.Windows.Point end)
        {
            if (markup is WpfLine line)
                return Math.Abs(line.X2 - line.X1) < 2 && Math.Abs(line.Y2 - line.Y1) < 2;

            if (markup is WpfPath)
                return Distance(_dragStart, end) < 2;

            if (markup is WpfPolyline brush)
            {
                if (brush.Points.Count < 2)
                    return true;

                var first = brush.Points[0];
                var last = brush.Points[^1];
                return Distance(first, last) < 1 &&
                    brush.Points.All(point => Distance(first, point) < 1);
            }

            return markup.Width < 2 || markup.Height < 2;
        }

        private void HandleSelectionPointerDown(MouseButtonEventArgs e)
        {
            var point = ClampToSelection(e.GetPosition(RootGrid));
            var item = FindMarkupAtPoint(point);
            SetSelectedMarkup(item);

            if (item is WpfTextBlock textBlock &&
                e.ClickCount >= 2)
            {
                BeginEditingExistingText(textBlock);
                e.Handled = true;
                return;
            }

            if (item != null &&
                _markupTool == CaptureMarkupTool.Move)
            {
                _isMoving = true;
                _moveStart = point;
                _moveLast = point;
                _moveOriginalPosition = GetMarkupPosition(item);
                RootGrid.CaptureMouse();
            }

            Toolbar.StatusText = item == null
                ? "No markup selected"
                : _markupTool == CaptureMarkupTool.Move
                    ? "Drag to move the selected markup"
                    : "Markup selected";
            e.Handled = true;
        }

        private UIElement? FindMarkupAtPoint(System.Windows.Point point)
        {
            for (var index = MarkupCanvas.Children.Count - 1; index >= 0; index--)
            {
                var item = MarkupCanvas.Children[index];
                if (item is UIElement element &&
                    IsPointOnMarkup(element, point))
                {
                    return element;
                }
            }

            return null;
        }

        private bool IsPointOnMarkup(UIElement item, System.Windows.Point point)
        {
            if (item is WpfLine line)
                return DistanceFromSegment(
                    point,
                    new System.Windows.Point(line.X1, line.Y1),
                    new System.Windows.Point(line.X2, line.Y2)) <=
                    Math.Max(6, line.StrokeThickness);

            if (item is WpfPolyline polyline)
            {
                for (var index = 1; index < polyline.Points.Count; index++)
                {
                    if (DistanceFromSegment(
                            point,
                            polyline.Points[index - 1],
                            polyline.Points[index]) <=
                        Math.Max(6, polyline.StrokeThickness))
                    {
                        return true;
                    }
                }
                return false;
            }

            if (item is WpfPath arrow)
            {
                if (arrow.Data == null)
                    return false;

                var geometry = arrow.Data.Clone();
                if (geometry == null)
                    return false;

                var pen = CreatePen(
                    arrow.Stroke,
                    Math.Max(arrow.StrokeThickness, 6));
                return geometry.FillContains(point) ||
                    geometry.StrokeContains(pen, point);
            }

            var bounds = GetMarkupBounds(item);
            return bounds.Contains(point);
        }

        private static double DistanceFromSegment(
            System.Windows.Point point,
            System.Windows.Point start,
            System.Windows.Point end)
        {
            var segmentX = end.X - start.X;
            var segmentY = end.Y - start.Y;
            var lengthSquared = segmentX * segmentX + segmentY * segmentY;
            if (lengthSquared < 0.0001)
                return Distance(point, start);

            var amount = ((point.X - start.X) * segmentX +
                          (point.Y - start.Y) * segmentY) / lengthSquared;
            amount = Math.Clamp(amount, 0, 1);
            var closest = new System.Windows.Point(
                start.X + amount * segmentX,
                start.Y + amount * segmentY);
            return Distance(point, closest);
        }

        private void SetSelectedMarkup(UIElement? item)
        {
            _selectedMarkup = item;
            UpdateMarkupSelectionVisual();
        }

        private void ClearMarkupSelection()
        {
            _selectedMarkup = null;
            UpdateMarkupSelectionVisual();
        }

        private void UpdateMarkupSelectionVisual()
        {
            if (_selectedMarkup == null ||
                !MarkupCanvas.Children.Contains(_selectedMarkup))
            {
                MarkupSelectionBorder.Visibility = Visibility.Collapsed;
                return;
            }

            var bounds = GetMarkupBounds(_selectedMarkup);
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                bounds = new System.Windows.Rect(
                    bounds.Left - 2,
                    bounds.Top - 2,
                    4,
                    4);
            }

            var left = Math.Max(_selection.Left, bounds.Left - 4);
            var top = Math.Max(_selection.Top, bounds.Top - 4);
            var right = Math.Min(_selection.Right, bounds.Right + 4);
            var bottom = Math.Min(_selection.Bottom, bounds.Bottom + 4);
            if (right <= left || bottom <= top)
            {
                MarkupSelectionBorder.Visibility = Visibility.Collapsed;
                return;
            }

            Canvas.SetLeft(MarkupSelectionBorder, left);
            Canvas.SetTop(MarkupSelectionBorder, top);
            MarkupSelectionBorder.Width = right - left;
            MarkupSelectionBorder.Height = bottom - top;
            MarkupSelectionBorder.Visibility = Visibility.Visible;
        }

        private System.Windows.Rect GetMarkupBounds(UIElement item)
        {
            if (item is WpfLine line)
            {
                var left = Math.Min(line.X1, line.X2);
                var top = Math.Min(line.Y1, line.Y2);
                return new System.Windows.Rect(
                    left,
                    top,
                    Math.Max(1, Math.Abs(line.X2 - line.X1)),
                    Math.Max(1, Math.Abs(line.Y2 - line.Y1)));
            }

            if (item is WpfPolyline polyline)
            {
                if (polyline.Points.Count == 0)
                    return new System.Windows.Rect();

                var left = polyline.Points.Min(point => point.X);
                var top = polyline.Points.Min(point => point.Y);
                var right = polyline.Points.Max(point => point.X);
                var bottom = polyline.Points.Max(point => point.Y);
                return new System.Windows.Rect(
                    new System.Windows.Point(left, top),
                    new System.Windows.Point(
                        Math.Max(left + 1, right),
                        Math.Max(top + 1, bottom)));
            }

            if (item is WpfPath arrow && arrow.Data != null)
            {
                if (arrow.Tag is ArrowMarkupData arrowData)
                    return GetArrowMarkupBounds(arrowData);

                var bounds = arrow.Data.Bounds;
                if (arrow.Data.Transform != null)
                    bounds = arrow.Data.Transform.TransformBounds(bounds);
                var padding = Math.Max(
                    2,
                    arrow.StrokeThickness / 2);
                bounds.Inflate(padding, padding);
                return new System.Windows.Rect(
                    bounds.Left,
                    bounds.Top,
                    Math.Max(1, bounds.Width),
                    Math.Max(1, bounds.Height));
            }

            if (item is WpfImage image)
            {
                return new System.Windows.Rect(
                    Canvas.GetLeft(image),
                    Canvas.GetTop(image),
                    image.Width,
                    image.Height);
            }

            if (item is WpfTextBlock textBlock)
            {
                textBlock.Measure(new System.Windows.Size(
                    double.PositiveInfinity,
                    double.PositiveInfinity));
                return new System.Windows.Rect(
                    Canvas.GetLeft(textBlock),
                    Canvas.GetTop(textBlock),
                    Math.Max(1, textBlock.DesiredSize.Width),
                    Math.Max(1, textBlock.DesiredSize.Height));
            }

            if (item is Shape shape)
            {
                var left = Canvas.GetLeft(shape);
                var top = Canvas.GetTop(shape);
                if (double.IsNaN(left)) left = 0;
                if (double.IsNaN(top)) top = 0;
                return new System.Windows.Rect(
                    left,
                    top,
                    shape.Width,
                    shape.Height);
            }

            item.Measure(new System.Windows.Size(
                double.PositiveInfinity,
                double.PositiveInfinity));
            return new System.Windows.Rect(
                Canvas.GetLeft(item),
                Canvas.GetTop(item),
                Math.Max(1, item.DesiredSize.Width),
                Math.Max(1, item.DesiredSize.Height));
        }

        private System.Windows.Point GetMarkupPosition(UIElement item)
        {
            var bounds = GetMarkupBounds(item);
            return bounds.TopLeft;
        }

        private System.Windows.Rect GetArrowMarkupBounds(
            ArrowMarkupData arrowData)
        {
            var start = arrowData.Start;
            var end = arrowData.End;
            var length = Distance(start, end);
            if (length < 0.001)
            {
                return new System.Windows.Rect(
                    end.X - 2,
                    end.Y - 2,
                    4,
                    4);
            }

            var deltaX = end.X - start.X;
            var deltaY = end.Y - start.Y;
            var unitX = deltaX / length;
            var unitY = deltaY / length;
            var normalX = -unitY;
            var normalY = unitX;
            var headLength = Math.Clamp(
                arrowData.Thickness * 4,
                10,
                24);
            headLength = Math.Min(
                headLength,
                length * 0.45);
            if (headLength < 1)
                headLength = 1;

            var basePoint = new System.Windows.Point(
                end.X - unitX * headLength,
                end.Y - unitY * headLength);
            var wingOffset = headLength * 0.48;
            var wingOne = new System.Windows.Point(
                basePoint.X + normalX * wingOffset,
                basePoint.Y + normalY * wingOffset);
            var wingTwo = new System.Windows.Point(
                basePoint.X - normalX * wingOffset,
                basePoint.Y - normalY * wingOffset);

            var left = Math.Min(
                start.X,
                Math.Min(end.X,
                    Math.Min(wingOne.X, wingTwo.X)));
            var top = Math.Min(
                start.Y,
                Math.Min(end.Y,
                    Math.Min(wingOne.Y, wingTwo.Y)));
            var right = Math.Max(
                start.X,
                Math.Max(end.X,
                    Math.Max(wingOne.X, wingTwo.X)));
            var bottom = Math.Max(
                start.Y,
                Math.Max(end.Y,
                    Math.Max(wingOne.Y, wingTwo.Y)));
            var strokePadding =
                Math.Max(
                    2,
                    arrowData.Thickness / 2);
            return new System.Windows.Rect(
                left - strokePadding,
                top - strokePadding,
                Math.Max(
                    1,
                    right - left + strokePadding * 2),
                Math.Max(
                    1,
                    bottom - top + strokePadding * 2));
        }

        private ArrowMarkupData? GetArrowMarkupDataFromGeometry(
            WpfPath arrow)
        {
            if (arrow.Tag is ArrowMarkupData arrowData)
                return arrowData;

            var bounds = arrow.Data?.Bounds;
            if (bounds == null)
                return null;

            var left = bounds.Value.Left;
            var top = bounds.Value.Top;
            var right = bounds.Value.Right;
            var bottom = bounds.Value.Bottom;
            var start = new System.Windows.Point(left, top);
            var end = new System.Windows.Point(right, bottom);
            return new ArrowMarkupData(
                start,
                end,
                arrow.StrokeThickness);
        }

        private void MoveSelectedMarkupBy(double deltaX, double deltaY)
        {
            if (_selectedMarkup == null)
                return;

            var bounds = GetMarkupBounds(_selectedMarkup);
            deltaX = Math.Clamp(
                deltaX,
                _selection.Left - bounds.Left,
                _selection.Right - bounds.Right);
            deltaY = Math.Clamp(
                deltaY,
                _selection.Top - bounds.Top,
                _selection.Bottom - bounds.Bottom);

            if (Math.Abs(deltaX) < 0.1 && Math.Abs(deltaY) < 0.1)
                return;

            MoveMarkupBy(_selectedMarkup, deltaX, deltaY);
            UpdateMarkupSelectionVisual();
        }

        private void MoveSelectedMarkupTo(System.Windows.Point position)
        {
            if (_selectedMarkup == null)
                return;

            var current = GetMarkupPosition(_selectedMarkup);
            MoveMarkupBy(
                _selectedMarkup,
                position.X - current.X,
                position.Y - current.Y);
            UpdateMarkupSelectionVisual();
        }

        private void MoveMarkupBy(UIElement item, double deltaX, double deltaY)
        {
            if (item is WpfLine line)
            {
                line.X1 += deltaX;
                line.Y1 += deltaY;
                line.X2 += deltaX;
                line.Y2 += deltaY;
                return;
            }

            if (item is WpfPolyline polyline)
            {
                for (var index = 0; index < polyline.Points.Count; index++)
                {
                    polyline.Points[index] = new System.Windows.Point(
                        polyline.Points[index].X + deltaX,
                        polyline.Points[index].Y + deltaY);
                }
                return;
            }

            if (item is WpfPath arrow)
            {
                var arrowData =
                    arrow.Tag as ArrowMarkupData ??
                    GetArrowMarkupDataFromGeometry(arrow);
                if (arrowData == null)
                    return;

                var moved = new ArrowMarkupData(
                    new System.Windows.Point(
                        arrowData.Start.X + deltaX,
                        arrowData.Start.Y + deltaY),
                    new System.Windows.Point(
                        arrowData.End.X + deltaX,
                        arrowData.End.Y + deltaY),
                    arrowData.Thickness);
                arrow.Data = CreateArrowGeometry(
                    moved.Start,
                    moved.End,
                    moved.Thickness);
                arrow.Tag = moved;
                return;
            }

            if (item is WpfImage mosaicImage)
            {
                var left = Canvas.GetLeft(mosaicImage);
                var top = Canvas.GetTop(mosaicImage);
                if (double.IsNaN(left)) left = 0;
                if (double.IsNaN(top)) top = 0;

                Canvas.SetLeft(mosaicImage, left + deltaX);
                Canvas.SetTop(mosaicImage, top + deltaY);
                RefreshMosaicImage(mosaicImage);
                return;
            }

            if (item is WpfTextBlock ||
                item is Shape)
            {
                var left = Canvas.GetLeft(item);
                var top = Canvas.GetTop(item);
                if (double.IsNaN(left)) left = 0;
                if (double.IsNaN(top)) top = 0;
                Canvas.SetLeft(item, left + deltaX);
                Canvas.SetTop(item, top + deltaY);
            }
        }

        private void RefreshMosaicImage(WpfImage mosaicImage)
        {
            var left = Canvas.GetLeft(mosaicImage);
            var top = Canvas.GetTop(mosaicImage);
            if (double.IsNaN(left)) left = 0;
            if (double.IsNaN(top)) top = 0;

            var displayRect = new System.Windows.Rect(
                left,
                top,
                mosaicImage.Width,
                mosaicImage.Height);
            var refreshed = CreateMosaicImage(displayRect);
            mosaicImage.Source = refreshed.Source;
            RenderOptions.SetBitmapScalingMode(
                mosaicImage,
                BitmapScalingMode.NearestNeighbor);
        }

        private void ApplyColorToSelectedMarkup(
            System.Windows.Media.Color color)
        {
            if (_selectedMarkup == null)
                return;

            var before = CaptureStyleSnapshot.Capture(_selectedMarkup);
            var brush = new SolidColorBrush(color);
            switch (_selectedMarkup)
            {
                case WpfTextBlock textBlock:
                    textBlock.Foreground = brush;
                    break;
                case WpfPath arrow:
                    arrow.Stroke = brush;
                    arrow.Fill = brush;
                    break;
                case Shape shape:
                    shape.Stroke = brush;
                    break;
            }
            var after = CaptureStyleSnapshot.Capture(_selectedMarkup);
            if (!before.Equals(after))
            {
                PushUndoHistory(new CaptureStyleHistoryEntry(
                    _selectedMarkup,
                    before,
                    after));
            }
            UpdateMarkupSelectionVisual();
        }

        private void ApplyThicknessToSelectedMarkup(double thickness)
        {
            if (_selectedMarkup is not Shape shape)
                return;

            var before = CaptureStyleSnapshot.Capture(_selectedMarkup);
            shape.StrokeThickness = thickness;
            var after = CaptureStyleSnapshot.Capture(_selectedMarkup);
            if (!before.Equals(after))
            {
                PushUndoHistory(new CaptureStyleHistoryEntry(
                    _selectedMarkup,
                    before,
                    after));
            }
            UpdateMarkupSelectionVisual();
        }

        private void ApplyFontSizeToSelectedMarkup(double fontSize)
        {
            if (_selectedMarkup is not WpfTextBlock textBlock)
                return;

            var before = CaptureStyleSnapshot.Capture(textBlock);
            textBlock.FontSize = fontSize;
            var after = CaptureStyleSnapshot.Capture(textBlock);
            if (!before.Equals(after))
            {
                PushUndoHistory(new CaptureStyleHistoryEntry(
                    textBlock,
                    before,
                    after));
            }
            UpdateMarkupSelectionVisual();
        }

        private void SetMarkupTool(CaptureMarkupTool tool)
        {
            if (tool != CaptureMarkupTool.Text)
                CommitActiveTextEntry();

            if (tool != CaptureMarkupTool.Select &&
                tool != CaptureMarkupTool.Move)
            {
                ClearMarkupSelection();
            }

            _markupTool = tool;
            Toolbar.SetSelectedTool(tool);
        }

        private void ToggleFontSizeMenu(object? sender, EventArgs e)
        {
            if (FontSizeMenu.Visibility == Visibility.Visible)
            {
                FontSizeMenu.Visibility = Visibility.Collapsed;
                return;
            }

            var menuWidth = 66;
            var menuHeight = 270;

            var buttonTopLeft = Toolbar.FontSizeButtonControl
                .TranslatePoint(
                    new System.Windows.Point(0, 0),
                    RootGrid);
            var toolbarLeft = Canvas.GetLeft(Toolbar);
            var toolbarTop = Canvas.GetTop(Toolbar);
            var toolbarBottom = toolbarTop + Toolbar.ActualHeight;

            var x = buttonTopLeft.X;
            var y = toolbarBottom + 8;

            if (y + menuHeight > RootGrid.ActualHeight - 8)
                y = toolbarTop - menuHeight - 8;

            x = Math.Clamp(
                x,
                8,
                Math.Max(8, RootGrid.ActualWidth - menuWidth - 8));
            y = Math.Clamp(
                y,
                8,
                Math.Max(8, RootGrid.ActualHeight - menuHeight - 8));

            Canvas.SetLeft(FontSizeMenu, x);
            Canvas.SetTop(FontSizeMenu, y);
            FontSizeMenu.Visibility = Visibility.Visible;
        }

        private void FontSizeMenuItem_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (sender is not WpfButton button ||
                !double.TryParse(
                    button.Tag as string,
                    out var fontSize))
            {
                return;
            }

            Toolbar.SetFontSize(fontSize);
            FontSizeMenu.Visibility = Visibility.Collapsed;
        }

        private void BeginTextEntry(System.Windows.Point start)
        {
            CommitActiveTextEntry();

            var textBox = new WpfTextBox
            {
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = _textFontSize,
                Foreground = new SolidColorBrush(_captureColor),
                Background = new SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(230, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(_captureColor),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                MinWidth = 80,
                MaxWidth = Math.Max(80, _selection.Right - start.X),
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                AcceptsTab = false
            };

            Canvas.SetLeft(textBox, start.X);
            Canvas.SetTop(textBox, start.Y);
            MarkupCanvas.Children.Add(textBox);
            _activeTextBox = textBox;

            textBox.KeyDown += TextEntry_KeyDown;
            textBox.LostKeyboardFocus += TextEntry_LostKeyboardFocus;
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    textBox.Focus();
                    textBox.CaretIndex = textBox.Text.Length;
                    textBox.SelectAll();
                }),
                System.Windows.Threading.DispatcherPriority.Input);
        }

        private void TextEntry_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                    return;

                CommitActiveTextEntry();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelActiveTextEntry();
                e.Handled = true;
            }
        }

        private void TextEntry_LostKeyboardFocus(
            object sender,
            KeyboardFocusChangedEventArgs e)
        {
            if (sender is WpfTextBox textBox &&
                ReferenceEquals(textBox, _activeTextBox))
            {
                CommitActiveTextEntry();
            }
        }

        private void CommitActiveTextEntry()
        {
            if (_activeTextBox == null)
                return;

            var textBox = _activeTextBox;
            _activeTextBox = null;

            var text = textBox.Text.TrimEnd('\r', '\n');
            if (_editingTextBlock != null)
            {
                var original = _editingTextBlock;
                _editingTextBlock = null;

                MarkupCanvas.Children.Remove(textBox);
                if (text.Length == 0)
                {
                    var removedOriginalIndex = MarkupCanvas.Children.IndexOf(original);
                    MarkupCanvas.Children.Remove(original);
                    if (removedOriginalIndex >= 0)
                        PushUndoHistory(new CaptureRemoveHistoryEntry(
                            original,
                            removedOriginalIndex));
                    ClearMarkupSelection();
                    UpdateHistoryButtons();
                    return;
                }

                var textBlock = new WpfTextBlock
                {
                    Text = text,
                    FontFamily = original.FontFamily,
                    FontSize = original.FontSize,
                    FontWeight = original.FontWeight,
                    Foreground = original.Foreground,
                    TextWrapping = TextWrapping.NoWrap
                };
                Canvas.SetLeft(textBlock, Canvas.GetLeft(original));
                Canvas.SetTop(textBlock, Canvas.GetTop(original));
                textBlock.MaxWidth = Math.Max(
                    40,
                    _selection.Right - Canvas.GetLeft(original));

                var replacedOriginalIndex = MarkupCanvas.Children.IndexOf(original);
                if (replacedOriginalIndex >= 0)
                {
                    MarkupCanvas.Children.Remove(original);
                    MarkupCanvas.Children.Insert(replacedOriginalIndex, textBlock);
                }
                else
                {
                    MarkupCanvas.Children.Add(textBlock);
                }

                if (!string.Equals(original.Text, text, StringComparison.Ordinal))
                {
                    PushUndoHistory(new CaptureReplaceTextHistoryEntry(
                        original,
                        textBlock,
                        replacedOriginalIndex >= 0 ? replacedOriginalIndex : MarkupCanvas.Children.Count - 1));
                }

                SetSelectedMarkup(textBlock);
                UpdateHistoryButtons();
                return;
            }

            var index = MarkupCanvas.Children.IndexOf(textBox);
            MarkupCanvas.Children.Remove(textBox);

            if (text.Length > 0)
            {
                var textBlock = new WpfTextBlock
                {
                    Text = text,
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                    FontSize = textBox.FontSize,
                    FontWeight = FontWeights.Normal,
                    Foreground = new SolidColorBrush(_captureColor),
                    TextWrapping = TextWrapping.NoWrap,
                    MaxWidth = Math.Max(40, _selection.Right - Canvas.GetLeft(textBox))
                };
                Canvas.SetLeft(textBlock, Canvas.GetLeft(textBox));
                Canvas.SetTop(textBlock, Canvas.GetTop(textBox));
                if (index >= 0 && index <= MarkupCanvas.Children.Count)
                    MarkupCanvas.Children.Insert(index, textBlock);
                else
                    MarkupCanvas.Children.Add(textBlock);

                PushUndoHistory(new CaptureAddHistoryEntry(
                    textBlock,
                    MarkupCanvas.Children.IndexOf(textBlock)));
                SetSelectedMarkup(textBlock);
                UpdateHistoryButtons();
            }
        }

        private void CancelActiveTextEntry()
        {
            if (_activeTextBox == null)
                return;

            var textBox = _activeTextBox;
            _activeTextBox = null;
            MarkupCanvas.Children.Remove(textBox);
            _editingTextBlock = null;
        }

        private void BeginEditingExistingText(WpfTextBlock textBlock)
        {
            CommitActiveTextEntry();

            var textBox = new WpfTextBox
            {
                Text = textBlock.Text,
                FontFamily = textBlock.FontFamily,
                FontSize = textBlock.FontSize,
                Foreground = textBlock.Foreground,
                Background = new SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(230, 255, 255, 255)),
                BorderBrush = textBlock.Foreground as MediaBrush
                    ?? new SolidColorBrush(_captureColor),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                MinWidth = Math.Max(80, textBlock.ActualWidth + 16),
                MaxWidth = Math.Max(80, _selection.Right - Canvas.GetLeft(textBlock)),
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                AcceptsTab = false
            };

            Canvas.SetLeft(textBox, Canvas.GetLeft(textBlock));
            Canvas.SetTop(textBox, Canvas.GetTop(textBlock));
            MarkupCanvas.Children.Add(textBox);
            _activeTextBox = textBox;
            _editingTextBlock = textBlock;

            textBox.KeyDown += TextEntry_KeyDown;
            textBox.LostKeyboardFocus += TextEntry_LostKeyboardFocus;
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    textBox.Focus();
                    textBox.CaretIndex = textBox.Text.Length;
                    textBox.SelectAll();
                }),
                System.Windows.Threading.DispatcherPriority.Input);
        }

        private async void RunOcrAsync(object? sender, EventArgs e)
        {
            if (_isRecognizingText)
                return;

            if (_phase != CapturePhase.Mark)
            {
                Toolbar.StatusText = "Select an area before running OCR";
                return;
            }

            CommitActiveTextEntry();
            _isRecognizingText = true;
            Toolbar.SetOcrBusy(true);
            Toolbar.StatusText = "Recognizing text...";

            try
            {
                var croppedSource = new CroppedBitmap(
                    _desktopImage,
                    new Int32Rect(
                        _selectionPixels.X,
                        _selectionPixels.Y,
                        _selectionPixels.Width,
                        _selectionPixels.Height));
                var convertedSource = new FormatConvertedBitmap(
                    croppedSource,
                    PixelFormats.Bgra32,
                    null,
                    0);

                var pixelWidth = convertedSource.PixelWidth;
                var pixelHeight = convertedSource.PixelHeight;
                var stride = pixelWidth * 4;
                var pixels = new byte[stride * pixelHeight];
                convertedSource.CopyPixels(pixels, stride, 0);

                using var softwareBitmap = new SoftwareBitmap(
                    BitmapPixelFormat.Bgra8,
                    pixelWidth,
                    pixelHeight,
                    BitmapAlphaMode.Premultiplied);
                softwareBitmap.CopyFromBuffer(pixels.AsBuffer());

                var (result, engine) =
                    await RecognizeWithBestEngineAsync(
                        softwareBitmap,
                        _ocrLanguageTag);
                var recognizedText = string.Join(
                    Environment.NewLine,
                    result.Lines
                        .Select(line => line.Text?.Trim())
                        .Where(text => !string.IsNullOrWhiteSpace(text)));

                if (string.IsNullOrWhiteSpace(recognizedText))
                {
                    await Dispatcher.InvokeAsync(
                        new Action(() => Toolbar.StatusText = "No text found"),
                        System.Windows.Threading.DispatcherPriority.Input);
                    return;
                }

                await Dispatcher.InvokeAsync(
                    new Action(() => AddOcrTextItems(result.Lines)),
                    System.Windows.Threading.DispatcherPriority.Input);

                await Dispatcher.InvokeAsync(
                    new Action(() =>
                    {
                        try
                        {
                            System.Windows.Clipboard.SetText(recognizedText);
                            Toolbar.StatusText =
                                string.Equals(
                                    engine.RecognizerLanguage.DisplayName,
                                    string.Empty,
                                    StringComparison.Ordinal)
                                    ? "OCR text copied to clipboard"
                                    : $"OCR text copied ({engine.RecognizerLanguage.DisplayName})";
                        }
                        catch (ExternalException ex)
                        {
                            System.Windows.MessageBox.Show(
                                $"OCR text was recognized but could not be copied to the clipboard.\n\n{ex.Message}",
                                "ScreenBoxDrawer OCR",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                            Toolbar.StatusText = "OCR text added; clipboard copy failed";
                        }
                    }),
                    System.Windows.Threading.DispatcherPriority.Input);
            }
            catch (Exception ex) when (
                ex is InvalidOperationException ||
                ex is COMException ||
                ex is ArgumentException ||
                ex is UnauthorizedAccessException)
            {
                System.Windows.MessageBox.Show(
                    $"Text could not be recognized.\n\n{ex.Message}",
                    "ScreenBoxDrawer OCR",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                Toolbar.StatusText = "OCR failed";
            }
            finally
            {
                _isRecognizingText = false;
                Toolbar.SetOcrBusy(false);
            }
        }

        private static async Task<(OcrResult Result, OcrEngine Engine)>
            RecognizeWithBestEngineAsync(
                SoftwareBitmap softwareBitmap,
                string preferredLanguageTag)
        {
            var availableLanguages =
                OcrEngine.AvailableRecognizerLanguages;
            var candidates =
                GetOcrEngineCandidates(
                    availableLanguages,
                    preferredLanguageTag);

            if (candidates.Count == 0)
            {
                throw new InvalidOperationException(
                    "Windows OCR is unavailable. Install an OCR language pack for the text you want to recognize, then try again.");
            }

            OcrResult? bestResult = null;
            OcrEngine? bestEngine = null;
            var bestScore = int.MinValue;

            foreach (var language in candidates)
            {
                var engine =
                    OcrEngine.TryCreateFromLanguage(language);
                if (engine == null)
                    continue;

                var result = await engine.RecognizeAsync(softwareBitmap);
                var score = ScoreOcrResult(result, engine);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestResult = result;
                    bestEngine = engine;
                }
            }

            if (bestResult == null || bestEngine == null)
            {
                throw new InvalidOperationException(
                    "Windows OCR could not start a recognizer.");
            }

            return (bestResult, bestEngine);
        }

        private static List<Windows.Globalization.Language> GetOcrEngineCandidates(
            IReadOnlyList<Windows.Globalization.Language> availableLanguages,
            string preferredLanguageTag)
        {
            var candidates = new List<Windows.Globalization.Language>();

            if (!string.IsNullOrWhiteSpace(preferredLanguageTag))
            {
                var preferred = availableLanguages.FirstOrDefault(
                    language => string.Equals(
                        language.LanguageTag,
                        preferredLanguageTag,
                        StringComparison.OrdinalIgnoreCase));
                if (preferred != null)
                    candidates.Add(preferred);
                return candidates;
            }

            var profileEngine =
                OcrEngine.TryCreateFromUserProfileLanguages();

            var traditional = availableLanguages.FirstOrDefault(
                language => string.Equals(
                    language.LanguageTag,
                    "zh-Hant-HK",
                    StringComparison.OrdinalIgnoreCase));
            var simplified = availableLanguages.FirstOrDefault(
                language => string.Equals(
                    language.LanguageTag,
                    "zh-Hans-CN",
                    StringComparison.OrdinalIgnoreCase));
            var region = RegionInfo.CurrentRegion.TwoLetterISORegionName
                .ToUpperInvariant();
            var prefersTraditional =
                region is "HK" or "TW" or "MO";
            var prefersSimplified =
                region is "CN" or "SG";

            if (prefersTraditional && traditional != null)
                candidates.Add(traditional);
            else if (prefersSimplified && simplified != null)
                candidates.Add(simplified);

            if (profileEngine != null)
            {
                var profileLanguage = availableLanguages.FirstOrDefault(
                    language => string.Equals(
                        language.LanguageTag,
                        profileEngine.RecognizerLanguage.LanguageTag,
                        StringComparison.OrdinalIgnoreCase));
                if (profileLanguage != null &&
                    !candidates.Contains(profileLanguage))
                {
                    candidates.Add(profileLanguage);
                }
            }

            foreach (var language in availableLanguages)
            {
                if (candidates.Contains(language))
                    continue;

                var languageTag = language.LanguageTag;
                if (languageTag.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
                    candidates.Insert(
                        candidates.Count == 0 ? 0 : candidates.Count,
                        language);
            }

            foreach (var language in availableLanguages)
            {
                if (!candidates.Contains(language))
                    candidates.Add(language);
            }

            return candidates
                .DistinctBy(language => language.LanguageTag,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static int ScoreOcrResult(
            OcrResult result,
            OcrEngine engine)
        {
            var text = string.Join(
                "\n",
                result.Lines.Select(line => line.Text));
            var cjkCount = text.Count(IsCjkCharacter);
            var lineCount = result.Lines.Count;
            var charCount = text.Count(
                character => !char.IsWhiteSpace(character));

            var score =
                lineCount * 120 +
                charCount * 3 +
                cjkCount * 20;

            var tag = engine.RecognizerLanguage.LanguageTag;
            var region =
                RegionInfo.CurrentRegion.TwoLetterISORegionName
                    .ToUpperInvariant();
            if (tag.StartsWith("zh-Hant-", StringComparison.OrdinalIgnoreCase))
            {
                score += CountCharacters(text, TraditionalOnlyCharacters) * 40;
                if (region is "HK" or "TW" or "MO")
                    score += 500;
            }
            else if (tag.StartsWith("zh-Hans-", StringComparison.OrdinalIgnoreCase))
            {
                score += CountCharacters(text, SimplifiedOnlyCharacters) * 40;
                if (region is "CN" or "SG")
                    score += 500;
            }
            else
            {
                if (cjkCount == 0)
                    score += 250;
            }

            if (lineCount == 1 && charCount < 12)
                score -= 300;

            return score;
        }

        private static readonly char[] TraditionalOnlyCharacters =
            "氣溫週資料漢電臺點與專萬個這裡臨近隻廂錢燈轉體衛裡滙".ToCharArray();

        private static readonly char[] SimplifiedOnlyCharacters =
            "气温周资料汉电台点与专万这个这里临近只厢钱灯转体卫里汇".ToCharArray();

        private static int CountCharacters(
            string text,
            IReadOnlyCollection<char> characters)
        {
            return text.Count(character => characters.Contains(character));
        }

        private static bool IsCjkCharacter(char character)
        {
            return character is >= '\u3400' and <= '\u4DBF'
                or >= '\u4E00' and <= '\u9FFF'
                or >= '\uF900' and <= '\uFAFF';
        }

        private void AddOcrTextItems(IEnumerable<OcrLine> lines)
        {
            var textItems = new List<WpfTextBlock>();
            var scaleX = _selection.Width / Math.Max(1, _selectionPixels.Width);
            var scaleY = _selection.Height / Math.Max(1, _selectionPixels.Height);
            var startIndex = MarkupCanvas.Children.Count;

            foreach (var line in lines)
            {
                var text = line.Text?.Trim();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var words = line.Words;
                if (words.Count == 0)
                    continue;

                var leftPixel = words.Min(word => word.BoundingRect.X);
                var topPixel = words.Min(word => word.BoundingRect.Y);
                var rightPixel = words.Max(word =>
                    word.BoundingRect.X + word.BoundingRect.Width);
                var bottomPixel = words.Max(word =>
                    word.BoundingRect.Y + word.BoundingRect.Height);
                var left = _selection.Left + leftPixel * scaleX;
                var top = _selection.Top + topPixel * scaleY;
                var lineWidth = Math.Max(1, (rightPixel - leftPixel) * scaleX);
                var lineHeight = Math.Max(1, (bottomPixel - topPixel) * scaleY);
                var fontSize = Math.Clamp(
                    Math.Min(_textFontSize, lineHeight * 72 / 96),
                    8,
                    48);

                var textBlock = new WpfTextBlock
                {
                    Text = text,
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                    FontSize = fontSize,
                    FontWeight = FontWeights.Normal,
                    Foreground = new SolidColorBrush(_captureColor),
                    TextWrapping = TextWrapping.NoWrap,
                    Width = lineWidth,
                    MaxWidth = Math.Max(
                        40,
                        _selection.Right - left)
                };
                System.Windows.Automation.AutomationProperties.SetName(
                    textBlock,
                    text);

                Canvas.SetLeft(textBlock, Math.Clamp(
                    left,
                    _selection.Left,
                    _selection.Right - 1));
                Canvas.SetTop(textBlock, Math.Clamp(
                    top,
                    _selection.Top,
                    _selection.Bottom - 1));
                MarkupCanvas.Children.Add(textBlock);
                textItems.Add(textBlock);
            }

            if (textItems.Count == 0)
            {
                Toolbar.StatusText = "No text found";
                return;
            }

            PushUndoHistory(new CaptureAddManyHistoryEntry(
                textItems,
                startIndex));
            SetSelectedMarkup(textItems[^1]);
            Toolbar.StatusText =
                $"OCR added {textItems.Count} text item" +
                (textItems.Count == 1 ? "" : "s");
        }

        private void PushUndoHistory(CaptureHistoryEntry entry)
        {
            _undoHistory.Add(entry);
            _redoHistory.Clear();
            UpdateHistoryButtons();
        }

        private void UpdateHistoryButtons()
        {
            Toolbar.SetUndoRedoEnabled(
                _undoHistory.Count > 0,
                _redoHistory.Count > 0);
        }

        private void UndoMarkup(object? sender, EventArgs e)
        {
            if (_activeTextBox != null)
            {
                CancelActiveTextEntry();
                Toolbar.StatusText = "Undid text";
                return;
            }

            if (_isMarking && _activeMarkup != null)
            {
                MarkupCanvas.Children.Remove(_activeMarkup);
                _activeMarkup = null;
                _isMarking = false;
                RootGrid.ReleaseMouseCapture();
                Toolbar.StatusText = "Undid markup";
                return;
            }

            if (_isMoving)
            {
                _isMoving = false;
                RootGrid.ReleaseMouseCapture();
                if (_selectedMarkup != null)
                    MoveSelectedMarkupTo(_moveOriginalPosition);
                UpdateMarkupSelectionVisual();
                Toolbar.StatusText = "Canceled move";
                return;
            }

            if (_undoHistory.Count == 0)
            {
                Toolbar.StatusText = "Nothing to undo";
                UpdateHistoryButtons();
                return;
            }

            var entry = _undoHistory[^1];
            _undoHistory.RemoveAt(_undoHistory.Count - 1);
            entry.Undo(this);
            _redoHistory.Add(entry);
            UpdateHistoryButtons();
            Toolbar.StatusText = "Undo";
        }

        private void RedoMarkup(object? sender, EventArgs e)
        {
            if (_activeTextBox != null)
                CommitActiveTextEntry();

            if (_isMarking && _activeMarkup != null)
            {
                Toolbar.StatusText = "Finish the markup before redo";
                return;
            }

            if (_redoHistory.Count == 0)
            {
                Toolbar.StatusText = "Nothing to redo";
                UpdateHistoryButtons();
                return;
            }

            var entry = _redoHistory[^1];
            _redoHistory.RemoveAt(_redoHistory.Count - 1);
            entry.Redo(this);
            _undoHistory.Add(entry);
            UpdateHistoryButtons();
            Toolbar.StatusText = "Redo";
        }

        private void DeleteSelectedMarkup(object? sender, EventArgs e)
        {
            if (_activeTextBox != null)
                CommitActiveTextEntry();

            if (_selectedMarkup == null)
            {
                Toolbar.StatusText = "Select an item to delete";
                return;
            }

            var item = _selectedMarkup;
            var index = MarkupCanvas.Children.IndexOf(item);
            if (index < 0)
            {
                ClearMarkupSelection();
                return;
            }

            MarkupCanvas.Children.Remove(item);
            ClearMarkupSelection();
            PushUndoHistory(new CaptureRemoveHistoryEntry(item, index));
            UpdateHistoryButtons();
            Toolbar.StatusText = "Deleted markup";
        }

        private bool TryCopySelection()
        {
            try
            {
                System.Windows.Clipboard.SetImage(RenderSelection());
                Toolbar.StatusText = "Copied to clipboard";
                return true;
            }
            catch (ExternalException ex)
            {
                System.Windows.MessageBox.Show(
                    $"The captured image could not be copied to the clipboard.\n\n{ex.Message}",
                    "ScreenBoxDrawer",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }
        }

        private void CopyButton_Click(object? sender, EventArgs e)
        {
            TryCopySelection();
        }

        private void SaveButton_Click(object? sender, EventArgs e)
        {
            TrySaveCapture(false);
        }

        private void SaveAsButton_Click(object? sender, EventArgs e)
        {
            TrySaveCapture(true);
        }

        private void TrySaveCapture(bool saveAs)
        {
            CommitActiveTextEntry();
            var image = RenderSelection();
            var path = saveAs
                ? ChooseSaveAsPath()
                : ChooseDefaultSavePath();

            if (string.IsNullOrWhiteSpace(path))
                return;

            try
            {
                var directory = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(directory))
                    Directory.CreateDirectory(directory);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(WicBitmapFrame.Create(image));
                using var stream = File.Create(path);
                encoder.Save(stream);

                _lastSavedPath = path;
                Toolbar.StatusText = $"Saved: {System.IO.Path.GetFileName(path)}";
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is UnauthorizedAccessException ||
                ex is System.Security.SecurityException)
            {
                System.Windows.MessageBox.Show(
                    $"The captured image could not be saved.\n\n{ex.Message}",
                    "ScreenBoxDrawer",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private string? ChooseDefaultSavePath()
        {
            if (!string.IsNullOrWhiteSpace(_lastSavedPath))
                return _lastSavedPath;

            var directory = _captureSaveFolder;
            if (string.IsNullOrWhiteSpace(directory))
                directory = Environment.GetFolderPath(
                    Environment.SpecialFolder.MyPictures);

            try
            {
                Directory.CreateDirectory(directory);
            }
            catch
            {
            }

            var timestamp = DateTime.Now.ToString(
                "yyyyMMdd-HHmmss",
                CultureInfo.InvariantCulture);
            return System.IO.Path.Combine(directory, $"ScreenBoxDrawer-{timestamp}.png");
        }

        private string? ChooseSaveAsPath()
        {
            using var dialog = new FormsSaveFileDialog
            {
                Title = "Save captured screenshot",
                Filter = "PNG image (*.png)|*.png",
                DefaultExt = "png",
                AddExtension = true,
                InitialDirectory =
                    Directory.Exists(_captureSaveFolder)
                        ? _captureSaveFolder
                        : Environment.GetFolderPath(
                            Environment.SpecialFolder.MyPictures),
                FileName =
                    !string.IsNullOrWhiteSpace(_lastSavedPath)
                        ? System.IO.Path.GetFileName(_lastSavedPath)
                        : $"ScreenBoxDrawer-{DateTime.Now:yyyyMMdd-HHmmss}.png"
            };

            return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK
                ? dialog.FileName
                : null;
        }

        private void FinishButton_Click(object? sender, EventArgs e)
        {
            CommitActiveTextEntry();
            if (TryCopySelection())
                Close();
        }

        private void CloseButton_Click(object? sender, EventArgs e)
        {
            Close();
        }

        private void Window_KeyDown(object sender, WpfKeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (e.Key == Key.Z)
                {
                    UndoMarkup(sender, EventArgs.Empty);
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.Y ||
                    ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift &&
                     e.Key == Key.Z))
                {
                    RedoMarkup(sender, EventArgs.Empty);
                    e.Handled = true;
                    return;
                }
            }

            if ((e.Key == Key.Delete || e.Key == Key.Back) &&
                _activeTextBox == null)
            {
                DeleteSelectedMarkup(sender, EventArgs.Empty);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (FontSizeMenu.Visibility == Visibility.Visible)
                {
                    FontSizeMenu.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }

                Close();
                e.Handled = true;
            }
        }

        private BitmapSource RenderSelection()
        {
            var sourceRect = _selectionPixels;
            var croppedImage = new CroppedBitmap(
                _desktopImage,
                new Int32Rect(sourceRect.X, sourceRect.Y, sourceRect.Width, sourceRect.Height));
            croppedImage.Freeze();

            var scaleX = sourceRect.Width / _selection.Width;
            var scaleY = sourceRect.Height / _selection.Height;
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawImage(
                    croppedImage,
                    new System.Windows.Rect(0, 0, sourceRect.Width, sourceRect.Height));

                foreach (var child in MarkupCanvas.Children)
                {
                    if (child is WpfImage mosaicImage)
                    {
                        var left = Canvas.GetLeft(mosaicImage);
                        var top = Canvas.GetTop(mosaicImage);
                        var imageRect = new System.Windows.Rect(
                            (left - _selection.Left) * scaleX,
                            (top - _selection.Top) * scaleY,
                            mosaicImage.Width * scaleX,
                            mosaicImage.Height * scaleY);
                        context.DrawImage(
                            mosaicImage.Source,
                            imageRect);
                    }
                    else if (child is WpfTextBlock textBlock)
                    {
                        var textBrush = textBlock.Foreground as MediaBrush
                            ?? System.Windows.Media.Brushes.Black;
                        var typeface = new Typeface(
                            textBlock.FontFamily,
                            textBlock.FontStyle,
                            textBlock.FontWeight,
                            textBlock.FontStretch);
                        var formattedText = new FormattedText(
                            textBlock.Text,
                            CultureInfo.CurrentCulture,
                            textBlock.FlowDirection,
                            typeface,
                            textBlock.FontSize * scaleY,
                            textBrush,
                            VisualTreeHelper.GetDpi(this).PixelsPerDip);
                        context.DrawText(
                            formattedText,
                            ToImagePoint(
                                Canvas.GetLeft(textBlock),
                                Canvas.GetTop(textBlock),
                                scaleX,
                                scaleY));
                    }
                    else if (child is WpfPolyline brush)
                    {
                        var pen = CreatePen(
                            brush.Stroke,
                            brush.StrokeThickness * scaleX);
                        for (var index = 1; index < brush.Points.Count; index++)
                        {
                            context.DrawLine(
                                pen,
                                ToImagePoint(
                                    brush.Points[index - 1].X,
                                    brush.Points[index - 1].Y,
                                    scaleX,
                                    scaleY),
                                ToImagePoint(
                                    brush.Points[index].X,
                                    brush.Points[index].Y,
                                    scaleX,
                                    scaleY));
                        }
                    }
                    else if (child is WpfPath arrow)
                    {
                        var pen = CreatePen(
                            arrow.Stroke,
                            arrow.StrokeThickness * scaleX);
                        var geometry = arrow.Data?.Clone();
                        if (geometry != null)
                        {
                            var renderTransform = new Matrix(
                                scaleX,
                                0,
                                0,
                                scaleY,
                                -_selection.Left * scaleX,
                                -_selection.Top * scaleY);
                            var existingTransform =
                                geometry.Transform?.Value ?? Matrix.Identity;
                            geometry.Transform = new MatrixTransform(
                                existingTransform * renderTransform);
                            context.DrawGeometry(
                                arrow.Fill,
                                pen,
                                geometry);
                        }
                    }
                    else if (child is WpfLine line)
                    {
                        var pen = CreatePen(line.Stroke, line.StrokeThickness * scaleX);
                        context.DrawLine(
                            pen,
                            ToImagePoint(line.X1, line.Y1, scaleX, scaleY),
                            ToImagePoint(line.X2, line.Y2, scaleX, scaleY));
                    }
                    else if (child is WpfRectangle rectangle)
                    {
                        var pen = CreatePen(rectangle.Stroke, rectangle.StrokeThickness * scaleX);
                        context.DrawRectangle(
                            null,
                            pen,
                            ToImageRect(rectangle, scaleX, scaleY));
                    }
                    else if (child is WpfEllipse ellipse)
                    {
                        var pen = CreatePen(ellipse.Stroke, ellipse.StrokeThickness * scaleX);
                        var rect = ToImageRect(ellipse, scaleX, scaleY);
                        context.DrawEllipse(null, pen, new System.Windows.Point(
                            rect.Left + rect.Width / 2,
                            rect.Top + rect.Height / 2),
                            rect.Width / 2,
                            rect.Height / 2);
                    }
                }
            }

            var result = new RenderTargetBitmap(
                sourceRect.Width,
                sourceRect.Height,
                96,
                96,
                PixelFormats.Pbgra32);
            result.Render(visual);
            result.Freeze();
            return result;
        }

        private System.Windows.Point ToImagePoint(
            double x,
            double y,
            double scaleX,
            double scaleY)
        {
            return new System.Windows.Point(
                (x - _selection.Left) * scaleX,
                (y - _selection.Top) * scaleY);
        }

        private System.Windows.Rect ToImageRect(Shape shape, double scaleX, double scaleY)
        {
            var left = Canvas.GetLeft(shape);
            var top = Canvas.GetTop(shape);
            return new System.Windows.Rect(
                (left - _selection.Left) * scaleX,
                (top - _selection.Top) * scaleY,
                shape.Width * scaleX,
                shape.Height * scaleY);
        }

        private static MediaPen CreatePen(MediaBrush? brush, double thickness)
        {
            return new MediaPen(
                brush ?? System.Windows.Media.Brushes.Red,
                Math.Max(1, thickness));
        }

        private void UpdateSelectionVisual(System.Windows.Rect selection)
        {
            _selection = selection;
            if (selection.Width <= 0 || selection.Height <= 0)
            {
                SelectionBorder.Visibility = Visibility.Collapsed;
                return;
            }

            Canvas.SetLeft(SelectionBorder, selection.Left);
            Canvas.SetTop(SelectionBorder, selection.Top);
            SelectionBorder.Width = selection.Width;
            SelectionBorder.Height = selection.Height;
            SelectionBorder.Visibility = Visibility.Visible;
        }

        private void PositionToolbar()
        {
            const double edgeMargin = 8;
            const double gap = 12;

            if (RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0)
                return;

            Toolbar.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            Toolbar.VerticalAlignment = System.Windows.VerticalAlignment.Top;
            Toolbar.Visibility = Visibility.Visible;
            Toolbar.InvalidateMeasure();
            Toolbar.Measure(new System.Windows.Size(
                double.PositiveInfinity,
                double.PositiveInfinity));
            Toolbar.UpdateLayout();

            var toolbarWidth = Toolbar.DesiredSize.Width;
            var toolbarHeight = Toolbar.DesiredSize.Height;
            if (toolbarWidth <= 0)
                toolbarWidth = Toolbar.ActualWidth;
            if (toolbarHeight <= 0)
                toolbarHeight = Toolbar.ActualHeight;
            if (toolbarWidth <= 0)
                toolbarWidth = 760;
            if (toolbarHeight <= 0)
                toolbarHeight = 88;

            var selectionCenter = new System.Windows.Point(
                _selection.Left + _selection.Width / 2,
                _selection.Top + _selection.Height / 2);
            var selectionCenterScreen = RootGrid.PointToScreen(selectionCenter);
            var selectionMonitor = System.Windows.Forms.Screen.FromPoint(
                new DrawingPoint(
                    (int)Math.Round(selectionCenterScreen.X),
                    (int)Math.Round(selectionCenterScreen.Y)));

            var x = _selection.Left + (_selection.Width - toolbarWidth) / 2;
            var maxX = Math.Max(
                edgeMargin,
                RootGrid.ActualWidth - toolbarWidth - edgeMargin);
            x = Math.Clamp(x, edgeMargin, maxX);

            var belowY = _selection.Bottom + gap;
            var belowPoint = new System.Windows.Point(
                selectionCenter.X,
                belowY + toolbarHeight);
            var belowScreenPoint = RootGrid.PointToScreen(belowPoint);
            if (belowScreenPoint.Y <=
                selectionMonitor.WorkingArea.Bottom - edgeMargin)
            {
            Canvas.SetLeft(Toolbar, x);
            Canvas.SetTop(Toolbar, belowY);
            }
            else
            {
                var aboveY = _selection.Top - toolbarHeight - gap;
                var abovePoint = new System.Windows.Point(
                    selectionCenter.X,
                    aboveY);
                var aboveScreenPoint = RootGrid.PointToScreen(abovePoint);

                if (aboveScreenPoint.Y >=
                    selectionMonitor.WorkingArea.Top + edgeMargin)
                {
                    Canvas.SetLeft(Toolbar, x);
                    Canvas.SetTop(Toolbar, aboveY);
                }
                else
                {
                    var rightX = _selection.Right + gap;
                    var rightPoint = new System.Windows.Point(
                        rightX + toolbarWidth,
                        _selection.Top + toolbarHeight);
                    var rightScreenPoint = RootGrid.PointToScreen(rightPoint);
                    if (rightScreenPoint.X <=
                        selectionMonitor.WorkingArea.Right - edgeMargin)
                    {
                        var sideY = Math.Clamp(
                            _selection.Top,
                            edgeMargin,
                            Math.Max(
                                edgeMargin,
                                RootGrid.ActualHeight - toolbarHeight - edgeMargin));
                        Canvas.SetLeft(Toolbar, rightX);
                        Canvas.SetTop(Toolbar, sideY);
                    }
                    else
                    {
                        var leftX = _selection.Left - toolbarWidth - gap;
                        if (leftX >= edgeMargin)
                        {
                            var sideY = Math.Clamp(
                                _selection.Top,
                                edgeMargin,
                                Math.Max(
                                    edgeMargin,
                                    RootGrid.ActualHeight - toolbarHeight - edgeMargin));
                            Canvas.SetLeft(Toolbar, leftX);
                            Canvas.SetTop(Toolbar, sideY);
                        }
                        else
                        {
                            var centerY = _selection.Top +
                                (_selection.Height - toolbarHeight) / 2;
                            centerY = Math.Clamp(
                                centerY,
                                edgeMargin,
                                Math.Max(
                                    edgeMargin,
                                    RootGrid.ActualHeight - toolbarHeight - edgeMargin));
                            Canvas.SetLeft(Toolbar, x);
                            Canvas.SetTop(Toolbar, centerY);
                        }
                    }
                }
            }
            Toolbar.UpdateLayout();
            var toolbarTopLeft = Toolbar.PointToScreen(
                new System.Windows.Point(0, 0));
            var toolbarBottomRight = Toolbar.PointToScreen(
                new System.Windows.Point(
                    toolbarWidth,
                    toolbarHeight));
            try
            {
                var logPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                    "ScreenBoxDrawer",
                    "toolbar-edge-debug.log");
                Directory.CreateDirectory(
                    System.IO.Path.GetDirectoryName(logPath)!);
                File.AppendAllText(
                    logPath,
                    $"{DateTime.Now:HH:mm:ss.fff} " +
                    $"selection={_selection.Left:F1},{_selection.Top:F1}," +
                    $"{_selection.Width:F1}x{_selection.Height:F1} " +
                    $"selectionPixels={_selectionPixels.X},{_selectionPixels.Y}," +
                    $"{_selectionPixels.Width}x{_selectionPixels.Height} " +
                    $"toolbar={Canvas.GetLeft(Toolbar):F1},{Canvas.GetTop(Toolbar):F1}," +
                    $"{toolbarWidth:F1}x{toolbarHeight:F1} " +
                    $"screenWorking={selectionMonitor.WorkingArea.Left}," +
                    $"{selectionMonitor.WorkingArea.Top}," +
                    $"{selectionMonitor.WorkingArea.Width}x" +
                    $"{selectionMonitor.WorkingArea.Height}{Environment.NewLine}");
            }
            catch
            {
            }
            Toolbar.Visibility = Visibility.Visible;
            Toolbar.UpdateLayout();
        }

        private System.Windows.Point ClampToWindow(System.Windows.Point point)
        {
            return new System.Windows.Point(
                Math.Clamp(point.X, 0, RootGrid.ActualWidth),
                Math.Clamp(point.Y, 0, RootGrid.ActualHeight));
        }

        private System.Windows.Point ClampToSelection(System.Windows.Point point)
        {
            return new System.Windows.Point(
                Math.Clamp(point.X, _selection.Left, _selection.Right),
                Math.Clamp(point.Y, _selection.Top, _selection.Bottom));
        }

        private DrawingRectangle CreateSourcePixelBounds(
            DrawingPoint first,
            DrawingPoint second)
        {
            var left = Math.Clamp(
                Math.Min(first.X, second.X) - _screenBounds.Left,
                0,
                _imagePixelWidth - 1);
            var top = Math.Clamp(
                Math.Min(first.Y, second.Y) - _screenBounds.Top,
                0,
                _imagePixelHeight - 1);
            var right = Math.Clamp(
                Math.Max(first.X, second.X) - _screenBounds.Left,
                left + 1,
                _imagePixelWidth);
            var bottom = Math.Clamp(
                Math.Max(first.Y, second.Y) - _screenBounds.Top,
                top + 1,
                _imagePixelHeight);
            return new DrawingRectangle(left, top, right - left, bottom - top);
        }

        private DrawingPoint GetCursorPosition()
        {
            if (NativeMethods.GetCursorPos(out var point))
                return point;

            var fallback = Mouse.GetPosition(RootGrid);
            var rootWidth = Math.Max(RootGrid.ActualWidth, 1);
            var rootHeight = Math.Max(RootGrid.ActualHeight, 1);
            return new DrawingPoint(
                (int)Math.Round(
                    _screenBounds.Left +
                    fallback.X * _imagePixelWidth / rootWidth),
                (int)Math.Round(
                    _screenBounds.Top +
                    fallback.Y * _imagePixelHeight / rootHeight));
        }

        private static System.Windows.Rect CreateBounds(
            System.Windows.Point first,
            System.Windows.Point second)
        {
            return new System.Windows.Rect(
                new System.Windows.Point(
                    Math.Min(first.X, second.X),
                    Math.Min(first.Y, second.Y)),
                new System.Windows.Point(
                    Math.Max(first.X, second.X),
                    Math.Max(first.Y, second.Y)));
        }

        private bool IsToolbarSource(DependencyObject? source)
        {
            while (source != null)
            {
                if (ReferenceEquals(source, Toolbar))
                    return true;
                source = VisualTreeHelper.GetParent(source);
            }

            return false;
        }

        private bool IsFontSizeMenuSource(DependencyObject? source)
        {
            while (source != null)
            {
                if (ReferenceEquals(source, FontSizeMenu))
                    return true;
                source = VisualTreeHelper.GetParent(source);
            }

            return false;
        }

        private bool IsActiveTextEntrySource(DependencyObject? source)
        {
            if (_activeTextBox == null)
                return false;

            while (source != null)
            {
                if (ReferenceEquals(source, _activeTextBox))
                    return true;
                source = VisualTreeHelper.GetParent(source);
            }

            return false;
        }

        private static (BitmapSource Image, DrawingRectangle Bounds) CaptureDesktop()
        {
            var monitorBounds = GetDisplayMonitorBounds();
            var bounds = monitorBounds.Count > 0
                ? CreateUnionBounds(monitorBounds)
                : GetVirtualScreenBoundsFallback();
            using var bitmap = new Bitmap(
                bounds.Width,
                bounds.Height,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(
                    bounds.Left,
                    bounds.Top,
                    0,
                    0,
                    bitmap.Size,
                    CopyPixelOperation.SourceCopy);
            }

            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return (image, bounds);
        }

        private sealed class ArrowMarkupData
        {
            public ArrowMarkupData(
                System.Windows.Point start,
                System.Windows.Point end,
                double thickness)
            {
                Start = start;
                End = end;
                Thickness = thickness;
            }

            public System.Windows.Point Start { get; }
            public System.Windows.Point End { get; }
            public double Thickness { get; }
        }

        private abstract class CaptureHistoryEntry
        {
            public abstract void Undo(CaptureWindow window);
            public abstract void Redo(CaptureWindow window);
        }

        private sealed class CaptureAddHistoryEntry : CaptureHistoryEntry
        {
            private readonly UIElement _item;
            private readonly int _index;

            public CaptureAddHistoryEntry(UIElement item, int index)
            {
                _item = item;
                _index = index;
            }

            public override void Undo(CaptureWindow window)
            {
                window.MarkupCanvas.Children.Remove(_item);
                if (ReferenceEquals(window._selectedMarkup, _item))
                    window.ClearMarkupSelection();
            }

            public override void Redo(CaptureWindow window)
            {
                var index = Math.Clamp(
                    _index,
                    0,
                    window.MarkupCanvas.Children.Count);
                window.MarkupCanvas.Children.Insert(index, _item);
                window.SetSelectedMarkup(_item);
            }
        }

        private sealed class CaptureAddManyHistoryEntry : CaptureHistoryEntry
        {
            private readonly IReadOnlyList<UIElement> _items;
            private readonly int _startIndex;

            public CaptureAddManyHistoryEntry(
                IEnumerable<UIElement> items,
                int startIndex)
            {
                _items = items.ToList();
                _startIndex = startIndex;
            }

            public override void Undo(CaptureWindow window)
            {
                foreach (var item in _items)
                    window.MarkupCanvas.Children.Remove(item);

                window.ClearMarkupSelection();
            }

            public override void Redo(CaptureWindow window)
            {
                for (var index = 0; index < _items.Count; index++)
                {
                    var insertIndex = Math.Clamp(
                        _startIndex + index,
                        0,
                        window.MarkupCanvas.Children.Count);
                    window.MarkupCanvas.Children.Insert(insertIndex, _items[index]);
                }

                if (_items.Count > 0)
                    window.SetSelectedMarkup(_items[^1]);
            }
        }

        private sealed class CaptureRemoveHistoryEntry : CaptureHistoryEntry
        {
            private readonly UIElement _item;
            private readonly int _index;

            public CaptureRemoveHistoryEntry(UIElement item, int index)
            {
                _item = item;
                _index = index;
            }

            public override void Undo(CaptureWindow window)
            {
                var index = Math.Clamp(
                    _index,
                    0,
                    window.MarkupCanvas.Children.Count);
                window.MarkupCanvas.Children.Insert(index, _item);
                window.SetSelectedMarkup(_item);
            }

            public override void Redo(CaptureWindow window)
            {
                window.MarkupCanvas.Children.Remove(_item);
                if (ReferenceEquals(window._selectedMarkup, _item))
                    window.ClearMarkupSelection();
            }
        }

        private sealed class CaptureMoveHistoryEntry : CaptureHistoryEntry
        {
            private readonly UIElement _item;
            private readonly System.Windows.Point _oldPosition;
            private readonly System.Windows.Point _newPosition;

            public CaptureMoveHistoryEntry(
                UIElement item,
                System.Windows.Point oldPosition,
                System.Windows.Point newPosition)
            {
                _item = item;
                _oldPosition = oldPosition;
                _newPosition = newPosition;
            }

            public override void Undo(CaptureWindow window)
            {
                window.SetSelectedMarkup(_item);
                var current = window.GetMarkupPosition(_item);
                window.MoveMarkupBy(
                    _item,
                    _oldPosition.X - current.X,
                    _oldPosition.Y - current.Y);
                window.UpdateMarkupSelectionVisual();
            }

            public override void Redo(CaptureWindow window)
            {
                window.SetSelectedMarkup(_item);
                var current = window.GetMarkupPosition(_item);
                window.MoveMarkupBy(
                    _item,
                    _newPosition.X - current.X,
                    _newPosition.Y - current.Y);
                window.UpdateMarkupSelectionVisual();
            }
        }

        private sealed class CaptureReplaceTextHistoryEntry : CaptureHistoryEntry
        {
            private readonly WpfTextBlock _oldItem;
            private readonly WpfTextBlock _newItem;
            private readonly int _index;

            public CaptureReplaceTextHistoryEntry(
                WpfTextBlock oldItem,
                WpfTextBlock newItem,
                int index)
            {
                _oldItem = oldItem;
                _newItem = newItem;
                _index = index;
            }

            public override void Undo(CaptureWindow window)
            {
                window.MarkupCanvas.Children.Remove(_newItem);
                var index = Math.Clamp(
                    _index,
                    0,
                    window.MarkupCanvas.Children.Count);
                window.MarkupCanvas.Children.Insert(index, _oldItem);
                window.SetSelectedMarkup(_oldItem);
            }

            public override void Redo(CaptureWindow window)
            {
                window.MarkupCanvas.Children.Remove(_oldItem);
                var index = Math.Clamp(
                    _index,
                    0,
                    window.MarkupCanvas.Children.Count);
                window.MarkupCanvas.Children.Insert(index, _newItem);
                window.SetSelectedMarkup(_newItem);
            }
        }

        private sealed class CaptureStyleHistoryEntry : CaptureHistoryEntry
        {
            private readonly UIElement _item;
            private readonly CaptureStyleSnapshot _before;
            private readonly CaptureStyleSnapshot _after;

            public CaptureStyleHistoryEntry(
                UIElement item,
                CaptureStyleSnapshot before,
                CaptureStyleSnapshot after)
            {
                _item = item;
                _before = before;
                _after = after;
            }

            public override void Undo(CaptureWindow window)
            {
                _before.Apply(_item);
                window.SetSelectedMarkup(_item);
            }

            public override void Redo(CaptureWindow window)
            {
                _after.Apply(_item);
                window.SetSelectedMarkup(_item);
            }
        }

        private sealed class CaptureStyleSnapshot : IEquatable<CaptureStyleSnapshot>
        {
            public CaptureStyleSnapshot(
                MediaBrush? stroke,
                MediaBrush? fill,
                double strokeThickness,
                MediaBrush? foreground,
                double fontSize)
            {
                Stroke = stroke;
                Fill = fill;
                StrokeThickness = strokeThickness;
                Foreground = foreground;
                FontSize = fontSize;
                StrokeSignature = GetBrushSignature(stroke);
                FillSignature = GetBrushSignature(fill);
                ForegroundSignature = GetBrushSignature(foreground);
            }

            public MediaBrush? Stroke { get; }
            public MediaBrush? Fill { get; }
            public double StrokeThickness { get; }
            public MediaBrush? Foreground { get; }
            public double FontSize { get; }
            private string StrokeSignature { get; }
            private string FillSignature { get; }
            private string ForegroundSignature { get; }

            public static CaptureStyleSnapshot Capture(UIElement item)
            {
                if (item is WpfTextBlock textBlock)
                {
                    return new CaptureStyleSnapshot(
                        null,
                        null,
                        0,
                        textBlock.Foreground,
                        textBlock.FontSize);
                }

                if (item is Shape shape)
                {
                    return new CaptureStyleSnapshot(
                        shape.Stroke,
                        shape.Fill,
                        shape.StrokeThickness,
                        null,
                        0);
                }

                return new CaptureStyleSnapshot(
                    null,
                    null,
                    0,
                    null,
                    0);
            }

            public void Apply(UIElement item)
            {
                if (item is WpfTextBlock textBlock)
                {
                    textBlock.Foreground = Foreground ?? textBlock.Foreground;
                    if (FontSize > 0)
                        textBlock.FontSize = FontSize;
                    return;
                }

                if (item is Shape shape)
                {
                    shape.Stroke = Stroke;
                    shape.Fill = Fill;
                    if (StrokeThickness > 0)
                        shape.StrokeThickness = StrokeThickness;
                }
            }

            public bool Equals(CaptureStyleSnapshot? other)
            {
                if (other == null)
                    return false;

                return StrokeSignature == other.StrokeSignature &&
                    FillSignature == other.FillSignature &&
                    Math.Abs(StrokeThickness - other.StrokeThickness) < 0.01 &&
                    ForegroundSignature == other.ForegroundSignature &&
                    Math.Abs(FontSize - other.FontSize) < 0.01;
            }

            public override bool Equals(object? obj)
            {
                return Equals(obj as CaptureStyleSnapshot);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    StrokeSignature,
                    FillSignature,
                    StrokeThickness,
                    ForegroundSignature,
                    FontSize);
            }

            private static string GetBrushSignature(MediaBrush? brush)
            {
                if (brush is SolidColorBrush solid)
                {
                    var color = solid.Color;
                    return
                        $"{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
                }

                return brush?.ToString() ?? string.Empty;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private static List<DrawingRectangle> GetDisplayMonitorBounds()
        {
            var bounds = new List<DrawingRectangle>();
            NativeMethods.EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (_, _, monitorRectPointer, _) =>
                {
                    if (monitorRectPointer != IntPtr.Zero)
                    {
                        var nativeRect =
                            Marshal.PtrToStructure<NativeRect>(monitorRectPointer);
                        bounds.Add(DrawingRectangle.FromLTRB(
                            nativeRect.Left,
                            nativeRect.Top,
                            nativeRect.Right,
                            nativeRect.Bottom));
                    }
                    return true;
                },
                IntPtr.Zero);
            return bounds;
        }

        private static DrawingRectangle CreateUnionBounds(
            IReadOnlyCollection<DrawingRectangle> monitorBounds)
        {
            var left = monitorBounds.Min(rectangle => rectangle.Left);
            var top = monitorBounds.Min(rectangle => rectangle.Top);
            var right = monitorBounds.Max(rectangle => rectangle.Right);
            var bottom = monitorBounds.Max(rectangle => rectangle.Bottom);
            return DrawingRectangle.FromLTRB(left, top, right, bottom);
        }

        private static DrawingRectangle GetVirtualScreenBoundsFallback()
        {
            return DrawingRectangle.FromLTRB(
                NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN) +
                    NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN) +
                    NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
        }

        private enum CapturePhase
        {
            Select,
            Mark
        }

    }
}
