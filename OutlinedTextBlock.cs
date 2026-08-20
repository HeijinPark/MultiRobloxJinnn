using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace MultiRobloxJinnn;

public class OutlinedTextBlock : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register("Text", typeof(string), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register("Stroke", typeof(Brush), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register("StrokeThickness", typeof(double), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register("FontSize", typeof(double), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontFamilyProperty = DependencyProperty.Register("FontFamily", typeof(FontFamily), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(new FontFamily("pack://application:,,,/Fonts/#Fredoka One"), FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontWeightProperty = DependencyProperty.Register("FontWeight", typeof(FontWeight), typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(FontWeights.ExtraBold, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, null, CoerceFontWeight));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }

    private static object CoerceFontWeight(DependencyObject d, object baseValue) => FontWeights.ExtraBold;

    private double RenderStrokeThickness => Math.Max(StrokeThickness, 0);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (string.IsNullOrEmpty(Text)) return new Size(0, 0);
        
        FormattedText formattedText = new FormattedText(
            Text, 
            CultureInfo.CurrentCulture, 
            System.Windows.FlowDirection.LeftToRight, // แก้ไขตรงนี้
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal),
            FontSize, 
            Brushes.Black, 
            new NumberSubstitution(), 
            1.25);
        
        return new Size(formattedText.Width + (RenderStrokeThickness * 2), formattedText.Height + (RenderStrokeThickness * 2));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (string.IsNullOrEmpty(Text)) return;

        FormattedText formattedText = new FormattedText(
            Text, 
            CultureInfo.CurrentCulture, 
            System.Windows.FlowDirection.LeftToRight, // แก้ไขตรงนี้
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal),
            FontSize, 
            Brushes.Black, 
            new NumberSubstitution(), 
            1.25);

        Geometry textGeometry = formattedText.BuildGeometry(new Point(RenderStrokeThickness, RenderStrokeThickness));
        if (RenderStrokeThickness > 0)
        {
            var strokePen = new Pen(Stroke, RenderStrokeThickness)
            {
                LineJoin = PenLineJoin.Round,
                MiterLimit = 1
            };
            drawingContext.DrawGeometry(null, strokePen, textGeometry);
        }
        drawingContext.DrawGeometry(Fill, null, textGeometry);
    }
}