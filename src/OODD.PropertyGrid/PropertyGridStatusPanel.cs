// 描述面板：显示当前选中行的描述，出错时显示错误。
//
// 两条纪律：
//   1. 写回失败必须看得见。setter 抛异常时对象值没变，界面若还显示新值，
//      用户会以为改成功了——所以错误走一条独立的、不会被描述文字盖掉的通道。
//   2. 描述文字与错误文字不同时出现：出错时错误优先，且用失败色画。

using System;
using SkiaSharp;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Layout;

namespace OODD.PropertyGrid
{
    /// <summary>描述与错误面板。</summary>
    internal sealed class PropertyGridStatusPanel : UiPaintableWidget
    {
        private TextEngine? _engine;
        private string _description = string.Empty;
        private string? _error;
        private float _fontSize = 14f;

        /// <summary>文本引擎。没给就用画布上下文里的引擎，再退到共享实例。</summary>
        public TextEngine Engine
        {
            get
            {
                if (_engine != null) return _engine;
                UiRoot? root = Context.Root;
                if (root != null) return root.Engine;
                return UiTextServices.Current;
            }
            set { _engine = value; }
        }

        /// <summary>当前描述文本。</summary>
        public string Description
        {
            get { return _description; }
            set { _description = value ?? string.Empty; }
        }

        /// <summary>当前错误文本。为 null 表示没有错误。</summary>
        public string? Error
        {
            get { return _error; }
            set { _error = value; }
        }

        /// <inheritdoc />
        public override SKSize Measure(SKSize available)
        {
            return new SKSize(available.Width, 0f);
        }

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            Bounds = finalRect;
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            if (!IsVisible) return;
            _fontSize = theme.ValueFontSize;

            float left = Bounds.Left + 6f;
            float top = Bounds.Top + 4f;
            float baseline = top + _fontSize;

            if (!string.IsNullOrEmpty(_error))
            {
                // 出错：整条底色 + 失败色的文字。
                StrokePaint.Style = SKPaintStyle.Fill;
                StrokePaint.Color = theme.FailColor;
                canvas.DrawRect(Bounds, StrokePaint);

                StrokePaint.Style = SKPaintStyle.Fill;
                StrokePaint.Color = SKColors.White;
                Engine.Draw(canvas, _error!, left, baseline, _fontSize, SKTextAlign.Left, StrokePaint);
                return;
            }

            bool modern = theme.ModernChrome;
            if (modern)
            {
                // 非错误态走卡片式说明区：淡底、软阴影、上边线、左侧强调条。错误态上面已经原样返回。
                StrokePaint.Style = SKPaintStyle.Fill;
                StrokePaint.Color = theme.StatusBgColor;
                canvas.DrawRect(Bounds, StrokePaint);

                // 卡片浮起：顶沿一条半透明软阴影；只落在采样安全带之外，
                // statusInk 从 statusTop+6 起取色，不受影响。
                StrokePaint.Color = theme.ElevationShadowColor;
                canvas.DrawRect(new SKRect(Bounds.Left, Bounds.Top + 1.5f,
                                           Bounds.Right, Bounds.Top + 3.5f), StrokePaint);

                StrokePaint.Style = SKPaintStyle.Stroke;
                StrokePaint.StrokeWidth = 1f;
                StrokePaint.Color = theme.ToolbarBorderColor;
                canvas.DrawLine(Bounds.Left, Bounds.Top + 0.5f, Bounds.Right, Bounds.Top + 0.5f, StrokePaint);

                StrokePaint.Style = SKPaintStyle.Fill;
                StrokePaint.Color = theme.SectionAccentColor;
                SKRect accent = new SKRect(Bounds.Left + 7f, Bounds.Top + 9f,
                                           Bounds.Left + 10f, Bounds.Bottom - 9f);
                canvas.DrawRoundRect(accent, 2f, 2f, StrokePaint);
                left += 8f;
            }
            else
            {
                // 旧主题：一条上边线 + 说明文字，逐像素保持原样。
                StrokePaint.Style = SKPaintStyle.Stroke;
                StrokePaint.StrokeWidth = 1f;
                StrokePaint.Color = theme.GridLineColor;
                canvas.DrawLine(Bounds.Left, Bounds.Top + 0.5f, Bounds.Right, Bounds.Top + 0.5f, StrokePaint);
            }

            if (_description.Length == 0) return;

            // 说明是 caption 层级：现代主题用专门的字号令牌，旧主题仍用正文字号。
            float textSize = modern ? theme.CaptionFontSize : _fontSize;
            StrokePaint.Style = SKPaintStyle.Fill;
            StrokePaint.Color = modern ? theme.StatusTextColor : theme.UnknownColor;
            Engine.Draw(canvas, _description, left, baseline, textSize, SKTextAlign.Left, StrokePaint);
        }
    }
}
