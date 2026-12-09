// 画笔组：一套主题建一次，换主题只改 Color。
//
// 这条不是洁癖。属性编辑器的行数是"可见行 × 每行若干画笔"，
// 800 行的表若每帧 new 画笔，插入符动画就会把 GC 抖成卡顿。
// 探针阶段就把规矩立住，内核 L1/L7 直接沿用同一个形状。

using System;
using SkiaSharp;

namespace OODD.Ui
{
    public sealed class UiPaints : IDisposable
    {
        public readonly SKPaint Text = new SKPaint();
        public readonly SKPaint Value = new SKPaint();
        public readonly SKPaint Muted = new SKPaint();
        public readonly SKPaint Accent = new SKPaint();
        public readonly SKPaint Grid = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
        public readonly SKPaint Caret = new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true };
        public readonly SKPaint Focus = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2f, IsAntialias = true };
        public readonly SKPaint Fill = new SKPaint();
        public readonly SKPaint PopupBg = new SKPaint();

        private bool _disposed;

        public void Apply(UiTheme theme)
        {
            Text.Color = theme.LabelColor;
            Value.Color = theme.ValueColor;
            Muted.Color = theme.UnknownColor;
            Accent.Color = theme.AccentColor;
            Grid.Color = theme.GridLineColor;
            Caret.Color = theme.CaretColor;
            Caret.StrokeWidth = Math.Max(1f, theme.CaretWidth);
            Focus.Color = theme.FocusColor;
            Fill.Color = theme.SelectionColor;
            PopupBg.Color = theme.PopupBgColor;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Text.Dispose();
            Value.Dispose();
            Muted.Dispose();
            Accent.Dispose();
            Grid.Dispose();
            Caret.Dispose();
            Focus.Dispose();
            Fill.Dispose();
            PopupBg.Dispose();
        }
    }
}
