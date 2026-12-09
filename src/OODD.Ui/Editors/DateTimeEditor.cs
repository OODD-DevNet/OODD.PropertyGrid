// 日期时间编辑器：DateTime 与 DateTimeOffset。
//
// 派生自 TextEditor——打字的那部分（插入符、选区、IME、脏值闸门、失焦即提交）只有一份实现。
// 这里改的是"显示成什么样"与"提交前怎么收拾文本"：
//
//   · 显示：格式串决定（默认 "yyyy-MM-dd HH:mm:ss"），右对齐。
//   · 收拾：多种常见写法归一成格式串那一种，写回模型的值因此永远是一个口径。
//   · 步进：↑↓ 按一个单位加减（默认一天），撞到 DateTime 的边界就停住。
//   · 日历：值格右侧日历按钮 → 月视图网格弹层（IPopupGridContent 第二消费者）。
//
// 解析之所以要试多种写法：用户打 "2026/11/3"、"2026-11-3"、"20261103" 都是常见习惯，
// 只认一种写法的话，正确的东西会被判成非法。
//
// 日历弹层的三条渲染路（与拾色器同一条架构，见交接文档 0.25/0.26）：
//   内核轻量层 + WinForms 重量层都由内核 PaintContent 画成真月视图（二维命中 SelectAtPoint）；
//   其余六腿重量层由宿主按 Items（当月日期文本）画成竖直列表（下标命中 SelectItem）。
//   三路挑的是同一份日子，最后都落到 PickDay——保留时分秒与 DateTimeOffset 偏移。
//   翻月只在网格路有意义（箭头命中 → ChangeMonth → Changed 通知宿主重绘、不收层）；
//   六腿没有箭头，只显示当月日期、点一行挑一天。

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;
using OODD.Ui.Controls;
using OODD.Ui.Layer;

namespace OODD.Ui.Editors
{
    /// <summary>日期时间编辑器。</summary>
    public class DateTimeEditor : TextEditor, IPopupHostingEditor
    {
        /// <summary>默认格式。</summary>
        public const string DefaultFormat = "yyyy-MM-dd HH:mm:ss";

        /// <summary>常见写法的候选格式。第一个就是显示用的那个。</summary>
        private static readonly string[] AcceptFormats =
        {
            DefaultFormat,
            "yyyy-MM-dd HH:mm",
            "yyyy-MM-dd",
            "yyyy/MM/dd HH:mm:ss",
            "yyyy/MM/dd HH:mm",
            "yyyy/MM/dd",
            "yyyy.MM.dd",
            "yyyyMMdd",
            "yyyyMMddHHmmss",
        };

        // 日历网格的布局常量。绘制与命中测试共用 GetCalendarCellRect / 箭头矩形，
        // 两边各算一份必然错位（画出来的格点不中是最常见的症状）。
        /// <summary>日历列数（一周七天）。</summary>
        public const int CalendarColumns = 7;
        /// <summary>日历行数（固定六周，月视图高度稳定不随月份跳）。</summary>
        public const int CalendarRows = 6;
        private const float CalendarPadding = 6f;
        private const float CalendarGap = 2f;
        private const float CalendarTitleHeight = 22f;
        private const float CalendarWeekdayHeight = 16f;
        private const float CalendarMinWidth = 180f;

        private static readonly string[] WeekdayHeaders = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };

        private string _format = DefaultFormat;
        private TimeSpan _step = TimeSpan.FromDays(1);
        private bool _isOffset;

        // 日历弹层状态。PopupService 由网格在指针按下/传播引擎时挂上（IPopupHostingEditor 既有接线）。
        private IPopupService? _popupService;
        private bool _popupOpen;
        private int _viewYear = DateTime.Now.Year;
        private int _viewMonth = DateTime.Now.Month;

        /// <summary>构造日期时间编辑器。</summary>
        /// <param name="label">属性名。</param>
        /// <param name="initialValue">初始值文本。</param>
        public DateTimeEditor(string label, string initialValue)
            : base(label, initialValue)
        {
            AlignValue = SKTextAlign.Right;
        }

        /// <summary>显示与写回用的格式串。</summary>
        public string Format
        {
            get { return _format; }
            set { _format = string.IsNullOrEmpty(value) ? DefaultFormat : value; }
        }

        /// <summary>步进单位。默认一天。</summary>
        public TimeSpan Step
        {
            get { return _step; }
            set { _step = value; }
        }

        /// <summary>是否是带时区偏移的日期时间（DateTimeOffset）。</summary>
        public bool IsOffset
        {
            get { return _isOffset; }
            set { _isOffset = value; }
        }

        /// <summary>当前值（结构化）。解析不了时返回 null。</summary>
        public DateTime? CurrentDateTime
        {
            get { return TryParse(Text, out DateTime value) ? value : (DateTime?)null; }
        }

        /// <summary>
        /// 当前值（带偏移）。解析不了时返回 null。
        /// 偏移取自文本里写的那一段（<c>TryParseOffset</c>），不是本机时区——
        /// 用 <c>new DateTimeOffset(本地时间)</c> 会把 "+08:00" 悄悄换成本机偏移，值就变了。
        /// </summary>
        public DateTimeOffset? CurrentDateTimeOffset
        {
            get { return TryParseOffset(Text, out DateTimeOffset value) ? value : (DateTimeOffset?)null; }
        }

        // ---------- 日历弹层接线 ----------

        /// <summary>弹层服务。为空时点日历按钮不会打开弹层。由网格挂上。</summary>
        public IPopupService? PopupService
        {
            get { return _popupService; }
            set { _popupService = value; }
        }

        /// <summary>锚点格子下标。随弹层请求发给宿主；没有锚点时为 -1。</summary>
        public int OwnerCellIndex { get; set; } = -1;

        /// <summary>重量层竖直列表的行高（逻辑单位）。轻量层网格不用它，宿主画日期列表用。</summary>
        public float ItemHeight { get; set; } = 20f;

        /// <summary>弹层当前是否打开。由管理器的四条关闭路径经 OnPopupDismissed 复位。</summary>
        public bool IsPopupOpen
        {
            get { return _popupOpen; }
        }

        /// <summary>日历按钮的矩形（树坐标）。绘制与命中测试同源。</summary>
        public SKRect CalendarButtonBounds
        {
            get { return CalendarButtonRect(); }
        }

        /// <summary>日历年（当前显示哪一月）。翻月由 ChangeMonth 改。</summary>
        internal int ViewYear
        {
            get { return _viewYear; }
        }

        /// <summary>日历月（当前显示哪一月）。</summary>
        internal int ViewMonth
        {
            get { return _viewMonth; }
        }

        /// <summary>
        /// 打开日历弹层。走 L6 弹层请求，锚点指向本格。
        /// 只读/禁用格不开层——与 PickDay/StepBy 同一条只读纪律。
        /// </summary>
        /// <returns>弹层确实打开了 true。</returns>
        public bool OpenPopup()
        {
            IPopupService? service = _popupService;
            if (service == null) return false;
            if (!IsEnabled || IsReadOnly) return false;

            ResetViewToValue();
            SKRect content = ComputeCalendarBounds();
            SKRect surface = UiSurfaceMapping.ToSurface(content, this);
            var popup = new CalendarPopupContent(this, content, surface);
            _popupOpen = service.Show(popup);
            return _popupOpen;
        }

        /// <summary>开层时把视图摆到当前值所在的那一月（解析不了就用今天）。</summary>
        private void ResetViewToValue()
        {
            DateTime? basis = CurrentValueDate();
            DateTime moment = basis ?? DateTime.Now;
            _viewYear = moment.Year;
            _viewMonth = moment.Month;
        }

        /// <summary>弹层矩形（树坐标）：挂在本格下方，宽度至少够七天铺开。</summary>
        private SKRect ComputeCalendarBounds()
        {
            SKRect bounds = Bounds;
            float width = bounds.Width < CalendarMinWidth ? CalendarMinWidth : bounds.Width;
            float height = GetCalendarHeight(width);
            return new SKRect(bounds.Left, bounds.Bottom, bounds.Left + width, bounds.Bottom + height);
        }

        /// <summary>给定弹层宽度时的日历高度：标题 + 星期行 + 六周日格 + 留白与缝。</summary>
        /// <param name="width">弹层内容宽度（逻辑单位）。</param>
        public float GetCalendarHeight(float width)
        {
            float cell = CalendarCellSize(width);
            return 2f * CalendarPadding + CalendarTitleHeight + CalendarWeekdayHeight
                + CalendarRows * cell + (CalendarRows - 1) * CalendarGap;
        }

        /// <summary>
        /// 日历里第 index 号日格的矩形（0 起，逐行优先）。**绘制与命中测试共用这一份**：
        /// 轻量层绘制传 ContentBounds（树坐标），命中传 SurfaceBounds（表面坐标），
        /// 格宽只跟宽度有关、两个空间一致，于是画出来的格与点得中的格同源。
        /// </summary>
        /// <param name="index">日格下标（0..41）。</param>
        /// <param name="bounds">弹层内容矩形（与点同一坐标空间）。</param>
        public SKRect GetCalendarCellRect(int index, SKRect bounds)
        {
            float cell = CalendarCellSize(bounds.Width);
            int col = index % CalendarColumns;
            int row = index / CalendarColumns;
            float left = bounds.Left + CalendarPadding + col * (cell + CalendarGap);
            float top = bounds.Top + CalendarPadding + CalendarTitleHeight + CalendarWeekdayHeight + row * (cell + CalendarGap);
            return new SKRect(left, top, left + cell, top + cell);
        }

        /// <summary>上一月箭头矩形（标题行左端）。绘制与命中同源。</summary>
        public SKRect GetCalendarPrevArrowRect(SKRect bounds)
        {
            float top = bounds.Top + CalendarPadding;
            return new SKRect(bounds.Left + CalendarPadding, top + 2f,
                bounds.Left + CalendarPadding + CalendarTitleHeight, top + CalendarTitleHeight - 2f);
        }

        /// <summary>下一月箭头矩形（标题行右端）。绘制与命中同源。</summary>
        public SKRect GetCalendarNextArrowRect(SKRect bounds)
        {
            float top = bounds.Top + CalendarPadding;
            return new SKRect(bounds.Right - CalendarPadding - CalendarTitleHeight, top + 2f,
                bounds.Right - CalendarPadding, top + CalendarTitleHeight - 2f);
        }

        /// <summary>格宽：宽度扣掉留白与列缝后均分七天；过窄时夹到 10px，绘制与高度共用同一夹值。</summary>
        private static float CalendarCellSize(float width)
        {
            float inner = width - 2f * CalendarPadding - (CalendarColumns - 1) * CalendarGap;
            float cell = inner / CalendarColumns;
            return cell < 10f ? 10f : cell;
        }

        /// <summary>
        /// 第 index 号日格对应哪一天。月外的 leading/trailing 格返回 null（画成空格、点不中）。
        /// 周从周日起（与星期行表头 Su..Sa 同一口径）。
        /// </summary>
        internal DateTime? CellDate(int index)
        {
            if (index < 0 || index >= CalendarColumns * CalendarRows) return null;
            int leading = (int)new DateTime(_viewYear, _viewMonth, 1).DayOfWeek;
            int dayNum = index - leading + 1;
            int days = DateTime.DaysInMonth(_viewYear, _viewMonth);
            if (dayNum < 1 || dayNum > days) return null;
            return new DateTime(_viewYear, _viewMonth, dayNum);
        }

        /// <summary>翻月。撞到 DateTime 的年界（1..9999）就停住，返回 false（没有变化）。</summary>
        internal bool ChangeMonth(int delta)
        {
            int total = _viewYear * 12 + (_viewMonth - 1) + delta;
            int year = total / 12;
            int month = total % 12 + 1;
            if (year < 1 || year > 9999) return false;
            if (year == _viewYear && month == _viewMonth) return false;
            _viewYear = year;
            _viewMonth = month;
            return true;
        }

        /// <summary>当前值的日期部分（含偏移时取偏移前的本地日期）。解析不了返回 null。</summary>
        internal DateTime? CurrentValueDate()
        {
            if (_isOffset)
            {
                return TryParseOffset(Text, out DateTimeOffset dto) ? dto.DateTime : (DateTime?)null;
            }
            return TryParse(Text, out DateTime dt) ? dt : (DateTime?)null;
        }

        /// <summary>当月日期文本（六腿重量层按它画竖直列表，与轻量层网格挑的是同一份日子）。</summary>
        internal IReadOnlyList<string> BuildMonthItems()
        {
            int days = DateTime.DaysInMonth(_viewYear, _viewMonth);
            var list = new List<string>(days);
            for (int d = 1; d <= days; d++)
            {
                list.Add(new DateTime(_viewYear, _viewMonth, d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
            return list;
        }

        /// <summary>当前值在当月日期列表里的下标；不在当月返回 -1。</summary>
        internal int SelectedDayIndex()
        {
            DateTime? basis = CurrentValueDate();
            if (basis == null) return -1;
            DateTime moment = basis.Value;
            if (moment.Year != _viewYear || moment.Month != _viewMonth) return -1;
            return moment.Day - 1;
        }

        /// <summary>
        /// 挑一天写回。**保留时分秒与毫秒**（DateTimeOffset 还保留偏移）——
        /// 日历只该改"哪一天"，不该把用户原本设好的时刻悄悄抹成零点。
        /// 走既有 SetBuffer + CommitValue 脏值闸门：挑的就是当前日子时不发写回事件。
        /// </summary>
        internal bool PickDay(DateTime day)
        {
            if (!IsEnabled || IsReadOnly) return false;

            if (_isOffset)
            {
                DateTimeOffset cur;
                if (!TryParseOffset(Text, out cur)) cur = DateTimeOffset.Now;
                var next = new DateTimeOffset(day.Year, day.Month, day.Day,
                    cur.Hour, cur.Minute, cur.Second, cur.Millisecond, cur.Offset);
                SetBuffer(next.ToString(_format, CultureInfo.InvariantCulture));
                CommitValue();
                return true;
            }

            DateTime curDt;
            if (!TryParse(Text, out curDt)) curDt = DateTime.Now;
            var nextDt = new DateTime(day.Year, day.Month, day.Day,
                curDt.Hour, curDt.Minute, curDt.Second, curDt.Millisecond);
            SetBuffer(FormatValue(nextDt));
            CommitValue();
            return true;
        }

        // ---------- 步进 ----------

        /// <summary>加一个步进单位。撞到上界就停住，返回 false（没有变化）。</summary>
        public bool StepUp()
        {
            return StepBy(_step);
        }

        /// <summary>减一个步进单位。撞到下界就停住，返回 false（没有变化）。</summary>
        public bool StepDown()
        {
            return StepBy(-_step);
        }

        private bool StepBy(TimeSpan delta)
        {
            if (IsReadOnly) return false;

            if (!TryParse(Text, out DateTime current)) current = DateTime.Now;

            DateTime next;
            try
            {
                next = current + delta;
            }
            catch (ArgumentOutOfRangeException)
            {
                // 加减越界：停在边界上，不改。
                return false;
            }

            if (next == current) return false;

            SetBuffer(FormatValue(next));
            CommitValue();
            return true;
        }

        // ---------- 输入 ----------

        /// <inheritdoc />
        public override bool OnKey(KeyInfo key)
        {
            switch (key.Action)
            {
                case KeyAction.Up:
                    if (!IsEditing) return false;
                    return StepUp();
                case KeyAction.Down:
                    if (!IsEditing) return false;
                    return StepDown();
                default:
                    return base.OnKey(key);
            }
        }

        /// <inheritdoc />
        public override bool OnPointerDown(PointerPoint point)
        {
            // 点右侧日历按钮＝打开月视图弹层，不是开始打字。按钮在最右、与正文不重叠
            // （Arrange 里 ValueInsetRight 已让位）；只读/禁用格不开层（OpenPopup 自己守）。
            if (IsEnabled && !IsReadOnly && CalendarButtonRect().Contains(point.X, point.Y))
            {
                OpenPopup();
                return true;
            }
            return base.OnPointerDown(point);
        }

        /// <inheritdoc />
        public override bool OnTextInput(string text)
        {
            if (!IsAcceptable(text)) return false;
            return base.OnTextInput(text);
        }

        /// <summary>
        /// 这个字符能不能进缓冲区。日期时间只收数字与日期分隔符。
        /// 时区偏移的正号也要收——"+08:00" 里的加号是偏移的一部分，
        /// 不收的话带偏移的日期时间一个字符都打不进去。
        /// </summary>
        private static bool IsAcceptable(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '0' && c <= '9') continue;
                if (c == '-' || c == '+' || c == '/' || c == '.' || c == ' ' || c == ':') continue;
                return false;
            }

            return true;
        }

        // ---------- 提交 ----------

        /// <inheritdoc />
        protected override string PrepareCommitText(string text)
        {
            if (_isOffset)
            {
                if (!TryParseOffset(text, out DateTimeOffset offset)) return text.Trim();
                return offset.ToString(_format, CultureInfo.InvariantCulture);
            }

            if (!TryParse(text, out DateTime value)) return text.Trim();
            return FormatValue(value);
        }

        /// <inheritdoc />
        public override void ShowValue(object? value, string displayText)
        {
            if (value is DateTimeOffset offset)
            {
                base.ShowValue(value, offset.ToString(_format, CultureInfo.InvariantCulture));
                return;
            }

            if (value is DateTime moment)
            {
                base.ShowValue(value, FormatValue(moment));
                return;
            }

            base.ShowValue(value, displayText);
        }

        // ---------- 绘制 ----------

        /// <inheritdoc />
        public override void Arrange(SKRect finalRect)
        {
            // 日历按钮的宽度只跟行高有关，先按新矩形算出来再交给基类排文本：
            // 文本右边界需要 ValueInsetRight，而基类 Arrange 才是定它的那一处。
            Bounds = finalRect;
            ValueInsetRight = CalendarButtonRect().Width + 6f;
            base.Arrange(finalRect);
        }

        /// <inheritdoc />
        public override void Paint(SKCanvas canvas, UiTheme theme)
        {
            base.Paint(canvas, theme);

            // 只读/禁用格不画按钮：画一个点不开的按钮是误导。文本仍按让位排版，口径一致。
            if (!IsEnabled || IsReadOnly) return;
            DrawCalendarButton(canvas, theme, CalendarButtonRect());
        }

        /// <summary>日历按钮矩形（树坐标，值格最右）。绘制与命中测试同源。</summary>
        private SKRect CalendarButtonRect()
        {
            SKRect bounds = Bounds;
            float size = bounds.Height - 8f;
            if (size > 16f) size = 16f;
            if (size < 8f) size = 8f;
            float top = bounds.Top + (bounds.Height - size) * 0.5f;
            return new SKRect(bounds.Right - 4f - size, top, bounds.Right - 4f, top + size);
        }

        /// <summary>画一个日历图标：圆角外框 + 顶部色条 + 两只装订环 + 一个日点。矢量画，不依赖字体。</summary>
        private void DrawCalendarButton(SKCanvas canvas, UiTheme theme, SKRect r)
        {
            Brush.IsAntialias = true;

            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = theme.AccentColor;
            float headerY = r.Top + r.Height * 0.3f;
            canvas.DrawRect(new SKRect(r.Left + 1f, r.Top + 1f, r.Right - 1f, headerY), Brush);

            Brush.Style = SKPaintStyle.Stroke;
            Brush.StrokeWidth = 1f;
            Brush.Color = theme.ValueColor;
            canvas.DrawRoundRect(r, 2f, 2f, Brush);

            float ringX1 = r.Left + r.Width * 0.3f;
            float ringX2 = r.Left + r.Width * 0.7f;
            canvas.DrawLine(ringX1, r.Top - 1f, ringX1, r.Top + 2.5f, Brush);
            canvas.DrawLine(ringX2, r.Top - 1f, ringX2, r.Top + 2.5f, Brush);

            Brush.Style = SKPaintStyle.Fill;
            Brush.Color = theme.ValueColor;
            float dot = r.Width * 0.2f;
            float dotTop = headerY + (r.Bottom - headerY) * 0.35f;
            canvas.DrawRect(new SKRect(r.MidX - dot * 0.5f, dotTop, r.MidX + dot * 0.5f, dotTop + dot), Brush);
        }

        // ---------- 收拾 ----------

        private string FormatValue(DateTime value)
        {
            return value.ToString(_format, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 解析带偏移的日期时间。偏移必须一起解析回来——
        /// 只留本地时间、丢掉 "+08:00"，写回模型时那个值就变了。
        /// </summary>
        private bool TryParseOffset(string text, out DateTimeOffset value)
        {
            string trimmed = (text ?? string.Empty).Trim();
            value = default(DateTimeOffset);
            if (trimmed.Length == 0) return false;

            if (DateTimeOffset.TryParseExact(trimmed, _format, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out value))
            {
                return true;
            }

            for (int i = 0; i < AcceptFormats.Length; i++)
            {
                if (DateTimeOffset.TryParseExact(trimmed, AcceptFormats[i], CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out value))
                {
                    return true;
                }
            }

            return DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        /// <summary>
        /// 解析日期时间。先按格式串与常见写法逐个试，再退回宽松解析。
        /// 宽松解析放在最后：它会把 "3" 当成当天的 00:00，
        /// 放在前面的话，用户只想改个分钟也会被整成当天零点。
        /// </summary>
        private bool TryParse(string text, out DateTime value)
        {
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                value = default(DateTime);
                return false;
            }

            // 先试调用方指定的格式串，再试常见写法，最后才退回宽松解析。
            if (DateTime.TryParseExact(trimmed, _format, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out value))
            {
                return true;
            }

            for (int i = 0; i < AcceptFormats.Length; i++)
            {
                if (DateTime.TryParseExact(trimmed, AcceptFormats[i], CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out value))
                {
                    return true;
                }
            }

            return DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        // ---------- 弹层内容 ----------

        /// <summary>
        /// 日历弹层内容。轻量层与 WinForms 重量层都由内核 PaintContent 画成月视图（二维命中）；
        /// 其余六腿重量层由宿主按 Items（当月日期文本）画成竖直列表（下标命中）——三路挑的是同一份日子，
        /// 最后都落到 PickDay。翻月走 IPopupMutableContent.Changed 通知宿主重绘、不收层（见交接文档 0.26）。
        /// </summary>
        private sealed class CalendarPopupContent : IPopupGridContent, IPopupMutableContent, IPopupDismissAware
        {
            private readonly DateTimeEditor _owner;
            private readonly SKRect _contentBounds;
            private readonly SKRect _surfaceBounds;

            internal CalendarPopupContent(DateTimeEditor owner, SKRect contentBounds, SKRect surfaceBounds)
            {
                _owner = owner;
                _contentBounds = contentBounds;
                _surfaceBounds = surfaceBounds;
            }

            /// <summary>弹层被收掉（点外面 / ESC / 滚轮 / 选完收层）：抹掉"我开着弹层"的标记。</summary>
            public void OnPopupDismissed()
            {
                _owner._popupOpen = false;
            }

            /// <summary>翻月了：通知宿主重画。轻量层每击都 Kick，这条主要给 WinForms 独立窗 Invalidate。</summary>
            public event Action? Changed;

            public IReadOnlyList<string> Items
            {
                get { return _owner.BuildMonthItems(); }
            }

            public int SelectedIndex
            {
                get { return _owner.SelectedDayIndex(); }
            }

            public int OwnerCellIndex
            {
                get { return _owner.OwnerCellIndex; }
            }

            public object? Payload
            {
                get { return _owner; }
            }

            public float ItemHeight
            {
                get { return _owner.ItemHeight; }
            }

            public SKRect ContentBounds
            {
                get { return _contentBounds; }
            }

            public SKRect SurfaceBounds
            {
                get { return _surfaceBounds; }
            }

            /// <summary>重量层宿主点选第 index 项（当月第 index+1 天）：与轻量层挑同一份日子。</summary>
            public bool SelectItem(int index)
            {
                int days = DateTime.DaysInMonth(_owner._viewYear, _owner._viewMonth);
                if (index < 0 || index >= days) return false;
                return _owner.PickDay(new DateTime(_owner._viewYear, _owner._viewMonth, index + 1));
            }

            /// <summary>
            /// 轻量层二维命中：点箭头翻月（不收层），点日格挑日子（收层）。
            /// 命中几何与绘制同源（GetCalendarCellRect / 箭头矩形）。
            /// 返回 false 不一定是"没点中"——翻月也返回 false，为的是让管理器别收层。
            /// </summary>
            public bool SelectAtPoint(SKPoint surfacePoint)
            {
                if (_owner.GetCalendarPrevArrowRect(_surfaceBounds).Contains(surfacePoint.X, surfacePoint.Y))
                {
                    if (_owner.ChangeMonth(-1)) Changed?.Invoke();
                    return false;
                }
                if (_owner.GetCalendarNextArrowRect(_surfaceBounds).Contains(surfacePoint.X, surfacePoint.Y))
                {
                    if (_owner.ChangeMonth(1)) Changed?.Invoke();
                    return false;
                }

                for (int i = 0; i < CalendarColumns * CalendarRows; i++)
                {
                    SKRect cell = _owner.GetCalendarCellRect(i, _surfaceBounds);
                    if (!cell.Contains(surfacePoint.X, surfacePoint.Y)) continue;
                    DateTime? day = _owner.CellDate(i);
                    if (day == null) return false; // 点在月外空格：不挑、不收
                    // 挑日可能因脏值闸门没发事件（点的就是当前日子），但点中了一格就该收层——
                    // 返回 true 表示"命中了一格"，与值变没变无关（与拾色器同一条口径）。
                    _owner.PickDay(day.Value);
                    return true;
                }
                return false;
            }

            public void PaintContent(SKCanvas canvas, UiTheme theme, UiPaints paints)
            {
                SKRect box = _contentBounds;
                float radius = theme.ModernChrome ? theme.CornerRadius : 4f;

                using (var shadow = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.ModernChrome ? theme.ElevationShadowColor : new SKColor(0, 0, 0, 36) })
                {
                    canvas.DrawRoundRect(new SKRect(box.Left + 1f, box.Top + 2f, box.Right + 1f, box.Bottom + 2f), radius + 1f, radius + 1f, shadow);
                }

                using (var bg = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = theme.PopupBgColor })
                using (var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = theme.ModernChrome ? theme.ToolbarBorderColor : theme.GridLineColor })
                using (var selectedText = new SKPaint { IsAntialias = true, Color = SKColors.White })
                {
                    var rounded = new SKRoundRect(box, radius, radius);
                    canvas.DrawRoundRect(rounded, bg);
                    canvas.DrawRoundRect(rounded, border);

                    canvas.Save();
                    canvas.ClipRoundRect(rounded, antialias: true);

                    TextEngine engine = _owner.Engine;
                    float fontSize = theme.ValueFontSize;
                    SKPaint brush = _owner.Brush;
                    brush.IsAntialias = true;

                    // 标题行：左右箭头 + 居中年月。
                    SKRect prev = _owner.GetCalendarPrevArrowRect(box);
                    SKRect next = _owner.GetCalendarNextArrowRect(box);
                    float titleBaseline = prev.Top + (prev.Height + fontSize * 0.7f) * 0.5f;
                    engine.Draw(canvas, "<", prev.MidX, titleBaseline, fontSize, SKTextAlign.Center, paints.Value);
                    engine.Draw(canvas, ">", next.MidX, titleBaseline, fontSize, SKTextAlign.Center, paints.Value);
                    string title = _owner._viewYear.ToString("D4", CultureInfo.InvariantCulture)
                        + "-" + _owner._viewMonth.ToString("D2", CultureInfo.InvariantCulture);
                    engine.Draw(canvas, title, box.MidX, titleBaseline, fontSize, SKTextAlign.Center, paints.Value);

                    // 星期行：七个表头各自居中在本列。
                    float weekdayTop = box.Top + CalendarPadding + CalendarTitleHeight;
                    float weekdayBaseline = weekdayTop + (CalendarWeekdayHeight + fontSize * 0.7f) * 0.5f;
                    for (int c = 0; c < CalendarColumns; c++)
                    {
                        SKRect colCell = _owner.GetCalendarCellRect(c, box);
                        engine.Draw(canvas, WeekdayHeaders[c], colCell.MidX, weekdayBaseline,
                            fontSize * 0.85f, SKTextAlign.Center, paints.Muted);
                    }

                    // 日格：选中日填强调色、今天描一圈、日号居中。月外格留空。
                    DateTime today = DateTime.Today;
                    DateTime? selected = _owner.CurrentValueDate();
                    for (int i = 0; i < CalendarColumns * CalendarRows; i++)
                    {
                        DateTime? day = _owner.CellDate(i);
                        if (day == null) continue;
                        SKRect cell = _owner.GetCalendarCellRect(i, box);
                        DateTime d = day.Value;
                        bool isSelected = selected != null
                            && selected.Value.Year == d.Year && selected.Value.Month == d.Month && selected.Value.Day == d.Day;
                        bool isToday = d.Year == today.Year && d.Month == today.Month && d.Day == today.Day;

                        if (isSelected)
                        {
                            brush.Style = SKPaintStyle.Fill;
                            brush.Color = theme.AccentColor;
                            canvas.DrawRoundRect(cell, 3f, 3f, brush);
                        }
                        if (isToday && !isSelected)
                        {
                            brush.Style = SKPaintStyle.Stroke;
                            brush.StrokeWidth = 1.5f;
                            brush.Color = theme.AccentColor;
                            canvas.DrawRoundRect(new SKRect(cell.Left + 1f, cell.Top + 1f, cell.Right - 1f, cell.Bottom - 1f), 3f, 3f, brush);
                        }

                        float baseline = cell.Top + (cell.Height + fontSize * 0.7f) * 0.5f;
                        SKPaint numberPaint = isSelected ? selectedText : paints.Value;
                        engine.Draw(canvas, d.Day.ToString(CultureInfo.InvariantCulture), cell.MidX, baseline,
                            fontSize, SKTextAlign.Center, numberPaint);
                    }

                    canvas.Restore();
                }
            }
        }
    }
}