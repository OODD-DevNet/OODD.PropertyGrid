// 增量五的具体多字段编辑器：点 / 尺寸 / 矩形 / 二维向量 / 区间。
// 全部复用 MultiFieldEditor 的字段机制，只定义字段标签与数量。

using System;

namespace OODD.Ui.Editors
{
    /// <summary>System.Drawing.Point 编辑器：X / Y 两个数值字段。</summary>
    public sealed class PointEditor : MultiFieldEditor
    {
        public PointEditor(string label, string displayText) : base()
        {
            AddField("X", "0", true);
            AddField("Y", "0", true);
            ShowValue(null, displayText);
        }
    }

    /// <summary>System.Drawing.Size 编辑器：W / H 两个数值字段。</summary>
    public sealed class SizeEditor : MultiFieldEditor
    {
        public SizeEditor(string label, string displayText) : base()
        {
            AddField("W", "0", true);
            AddField("H", "0", true);
            ShowValue(null, displayText);
        }
    }

    /// <summary>System.Drawing.Rectangle 编辑器：X / Y / W / H 四个数值字段。</summary>
    public sealed class RectangleEditor : MultiFieldEditor
    {
        public RectangleEditor(string label, string displayText) : base()
        {
            AddField("X", "0", true);
            AddField("Y", "0", true);
            AddField("W", "0", true);
            AddField("H", "0", true);
            ShowValue(null, displayText);
        }
    }

    /// <summary>System.Drawing.PointF 编辑器（浮点二维类型）：X / Y 两个浮点字段。</summary>
    public sealed class PointFEditor : MultiFieldEditor
    {
        public PointFEditor(string label, string displayText) : base()
        {
            AddField("X", "0", true);
            AddField("Y", "0", true);
            ShowValue(null, displayText);
        }
    }

    /// <summary>区间编辑器：Min / Max 两个数值字段，且强制 Min ≤ Max。</summary>
    public sealed class RangeEditor : MultiFieldEditor
    {
        public RangeEditor(string label, string displayText) : base()
        {
            AddField("Min", "0", true);
            AddField("Max", "0", true);
            ShowValue(null, displayText);
        }

        protected override bool ValidateCommit(string combined)
        {
            // 基类先把"两个字段都得是数值"守住（IsNumber 的消费者就在那里）。
            if (!base.ValidateCommit(combined)) return false;

            string[] parts = SplitComma(combined);
            if (parts.Length != 2)
            {
                Reject("区间需要 Min 与 Max 两个数值。");
                return false;
            }

            if (!double.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double a)) return false;
            if (!double.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double b)) return false;
            if (a > b)
            {
                Reject("区间无效：Min (" + parts[0].Trim() + ") 不能大于 Max (" + parts[1].Trim() + ")。");
                return false;
            }

            return true;
        }
    }

    /// <summary>二维向量编辑器：X / Y 两个双精度字段（自身带的 Vector2D 类型）。</summary>
    public sealed class VectorEditor : MultiFieldEditor
    {
        /// <summary>构造向量编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="displayText">当前值格式化后的 "x, y" 文本。</param>
        public VectorEditor(string label, string displayText) : base()
        {
            AddField("X", "0", true);
            AddField("Y", "0", true);
            ShowValue(null, displayText);
        }
    }
}
