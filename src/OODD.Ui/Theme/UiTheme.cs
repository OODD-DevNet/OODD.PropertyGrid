// 度量与配色：探针只需要一套，但它按内核 L7 的形状写——
// 令牌化、与 DPI 无关（逻辑像素），宿主只负责在绘制前把画布缩放到 96dpi 逻辑单位。
//
// 第二十四批 UI 美化：`Light()` 的既有 15 个语义色与度量是截图门禁的取样基准，保持原值不动；
// 新外观走 `Modern()` 预设 + `ModernChrome` 门控，未启用的旧绘制路径逐像素不变。

using SkiaSharp;

namespace OODD.Ui
{
    public struct UiTheme
    {
        public SKColor LabelColor;
        public SKColor ValueColor;
        public SKColor AccentColor;
        public SKColor CaretColor;
        public SKColor FocusColor;
        public SKColor SelectionColor;
        public SKColor GridLineColor;
        public SKColor PanelColor;
        /// <summary>斑马纹：偶数行（下标为奇数的行）的浅底色。</summary>
        public SKColor RowStripeColor;
        /// <summary>悬停高亮：指针悬停在非选中行上的底色。</summary>
        public SKColor RowHoverColor;
        public SKColor PopupBgColor;
        public SKColor PassColor;
        public SKColor FailColor;
        public SKColor UnknownColor;

        /// <summary>现代外壳开关。false 时所有新增装饰不画，旧截图与旧宿主逐像素不变。</summary>
        public bool ModernChrome;

        /// <summary>窗口底色：现代预设里比表格卡片略冷，但三通道都大于 247，不给空白带添墨。</summary>
        public SKColor WindowBgColor;
        /// <summary>顶部搜索/工具条底色。</summary>
        public SKColor ToolbarBgColor;
        /// <summary>工具条、搜索框、卡片与弹层的通用描边色。</summary>
        public SKColor ToolbarBorderColor;
        /// <summary>分段按钮底。</summary>
        public SKColor ToolbarButtonBgColor;
        /// <summary>分段按钮选中底。</summary>
        public SKColor ToolbarButtonActiveBgColor;
        /// <summary>分段按钮常态文字。</summary>
        public SKColor ToolbarButtonTextColor;
        /// <summary>分类标题行底色。</summary>
        public SKColor GroupHeaderBgColor;
        /// <summary>分类标题行的胶囊底。</summary>
        public SKColor GroupHeaderChipColor;
        /// <summary>底部说明面板底色。</summary>
        public SKColor StatusBgColor;
        /// <summary>底部说明面板文字色。</summary>
        public SKColor StatusTextColor;
        /// <summary>数据行之间的淡分隔线。</summary>
        public SKColor RowSeparatorColor;

        // ---------- 第二十六批：组件状态令牌（语义色层） ----------
        // 上面那批是"按区域命名"的扁平令牌；这一批按 TinyVue 的
        // -bg-color / -border-color / -text-color + 状态后缀 组织，由
        // UiDesignTokens.Resolve 组合成四种交互态。旧主题不读它们，逐像素基线不变。

        /// <summary>控件表面（卡片、输入框、弹层）。</summary>
        public SKColor SurfaceColor;
        /// <summary>弱描边：静止态输入框、卡片内部分隔。</summary>
        public SKColor BorderSubtleColor;
        /// <summary>强描边：hover 态、需要强调的边界。</summary>
        public SKColor BorderStrongColor;
        /// <summary>次级文字：说明、副标题、单位后缀。</summary>
        public SKColor TextSecondaryColor;
        /// <summary>禁用态文字。</summary>
        public SKColor TextDisabledColor;
        /// <summary>hover 态表面。</summary>
        public SKColor StateHoverColor;
        /// <summary>active / 选中态表面。</summary>
        public SKColor StateActiveColor;
        /// <summary>focus 外环（半透明，画在实边框之外）。</summary>
        public SKColor StateFocusRingColor;
        /// <summary>禁用态表面。</summary>
        public SKColor StateDisabledSurfaceColor;
        /// <summary>浮起阴影（半透明，只画在卡片/工具条下沿）。</summary>
        public SKColor ElevationShadowColor;
        /// <summary>分组标题文字。</summary>
        public SKColor SectionTitleColor;
        /// <summary>分组强调色（标题左侧竖条、选中行指示条）。</summary>
        public SKColor SectionAccentColor;

        /// <summary>分组标题字号。旧主题等于 ValueFontSize，现代主题升一档形成字号层级。</summary>
        public float SectionTitleFontSize;
        /// <summary>辅助说明字号。</summary>
        public float CaptionFontSize;

        public float ValueFontSize;
        public float RowHeight;
        public float LabelLeft;
        public float LabelColumnWidth;
        public float ValueColumnWidth;
        public float CaretWidth;
        public float UnderlineDrop;
        public float RowPitch;
        /// <summary>现代外壳统一圆角。旧主题仍是 3f。</summary>
        public float CornerRadius;

        public static UiTheme Light()
        {
            UiTheme t = new UiTheme
            {
                LabelColor = new SKColor(40, 40, 40),
                ValueColor = new SKColor(20, 20, 20),
                AccentColor = new SKColor(0, 102, 204),
                CaretColor = new SKColor(0, 0, 0),
                FocusColor = new SKColor(0, 120, 215),
                SelectionColor = new SKColor(173, 216, 230),
                GridLineColor = new SKColor(221, 221, 221),
                PanelColor = new SKColor(250, 250, 250),
                RowStripeColor = new SKColor(242, 244, 247),
                RowHoverColor = new SKColor(224, 234, 246),
                PopupBgColor = new SKColor(255, 255, 255),
                PassColor = new SKColor(28, 128, 58),
                FailColor = new SKColor(196, 43, 28),
                UnknownColor = new SKColor(150, 150, 150),

                ValueFontSize = 14f,
                RowHeight = 24f,
                LabelLeft = 12f,
                LabelColumnWidth = 150f,
                ValueColumnWidth = 230f,
                CaretWidth = 1.5f,
                UnderlineDrop = 3f,
                RowPitch = 22f,
            };

            // 旧主题不画现代装饰；新增颜色都回落到它原本会用的语义色。
            t.ModernChrome = false;
            t.CornerRadius = 3f;
            t.WindowBgColor = t.PanelColor;
            t.ToolbarBgColor = t.PanelColor;
            t.ToolbarBorderColor = t.GridLineColor;
            t.ToolbarButtonBgColor = t.PanelColor;
            t.ToolbarButtonActiveBgColor = t.SelectionColor;
            t.ToolbarButtonTextColor = t.LabelColor;
            t.GroupHeaderBgColor = t.PanelColor;
            t.GroupHeaderChipColor = t.PanelColor;
            t.StatusBgColor = t.PanelColor;
            t.StatusTextColor = t.UnknownColor;
            t.RowSeparatorColor = t.GridLineColor;

            // 状态令牌在旧主题里一律回落到它原本会用的语义色：旧绘制路径不读它们，
            // 但反射式主题测试要求每个颜色字段在亮暗两套里都有值且亮度分开。
            t.SurfaceColor = t.PanelColor;
            t.BorderSubtleColor = t.GridLineColor;
            t.BorderStrongColor = t.GridLineColor;
            t.TextSecondaryColor = t.LabelColor;
            t.TextDisabledColor = t.UnknownColor;
            t.StateHoverColor = t.RowHoverColor;
            t.StateActiveColor = t.SelectionColor;
            t.StateFocusRingColor = new SKColor(0, 120, 215, 80);
            t.StateDisabledSurfaceColor = t.PanelColor;
            t.ElevationShadowColor = new SKColor(15, 23, 42, 36);
            t.SectionTitleColor = t.LabelColor;
            t.SectionAccentColor = t.AccentColor;
            t.SectionTitleFontSize = t.ValueFontSize;
            t.CaptionFontSize = 11f;
            return t;
        }

        public static UiTheme Dark()
        {
            UiTheme t = Light();
            t.LabelColor = new SKColor(210, 210, 210);
            t.ValueColor = new SKColor(235, 235, 235);
            t.CaretColor = new SKColor(255, 255, 255);
            t.SelectionColor = new SKColor(38, 79, 120);
            t.GridLineColor = new SKColor(64, 64, 64);
            t.PanelColor = new SKColor(32, 32, 32);
            t.PopupBgColor = new SKColor(48, 48, 48);
            t.RowStripeColor = new SKColor(42, 42, 42);
            t.RowHoverColor = new SKColor(56, 66, 80);

            // 深色也把新令牌补齐：主题测试用反射检查每个 SKColor 字段都非默认且亮暗有别。
            t.WindowBgColor = new SKColor(24, 28, 38);
            t.ToolbarBgColor = new SKColor(30, 35, 48);
            t.ToolbarBorderColor = new SKColor(64, 72, 88);
            t.ToolbarButtonBgColor = new SKColor(36, 42, 56);
            t.ToolbarButtonActiveBgColor = new SKColor(49, 86, 140);
            t.ToolbarButtonTextColor = new SKColor(210, 210, 210);
            t.GroupHeaderBgColor = new SKColor(30, 35, 48);
            t.GroupHeaderChipColor = new SKColor(40, 58, 88);
            t.StatusBgColor = new SKColor(26, 31, 42);
            t.StatusTextColor = new SKColor(100, 116, 139);
            t.RowSeparatorColor = new SKColor(64, 72, 88);

            // 深色也要把状态令牌整套分开：每个字段的 RGB 都与浅色明显不同，
            // 反射式断言才不会把"只改了 alpha"当成没分开。
            t.SurfaceColor = new SKColor(38, 44, 58);
            t.BorderSubtleColor = new SKColor(52, 60, 76);
            t.BorderStrongColor = new SKColor(96, 110, 134);
            t.TextSecondaryColor = new SKColor(148, 163, 184);
            t.TextDisabledColor = new SKColor(96, 106, 124);
            t.StateHoverColor = new SKColor(48, 58, 76);
            t.StateActiveColor = new SKColor(49, 86, 140);
            t.StateFocusRingColor = new SKColor(96, 165, 250, 90);
            t.StateDisabledSurfaceColor = new SKColor(28, 33, 44);
            t.ElevationShadowColor = new SKColor(0, 0, 0, 90);
            t.SectionTitleColor = new SKColor(226, 232, 240);
            t.SectionAccentColor = new SKColor(96, 165, 250);
            t.SectionTitleFontSize = 14f;
            t.CaptionFontSize = 11f;
            return t;
        }

        /// <summary>
        /// 现代浅色预设：更冷的蓝灰层次、卡片式表头/工具条/说明面板、统一圆角。
        /// 只有宿主显式调用 `UiHostBase.UseModernTheme()` 才启用，截图探针仍走 `Light()`。
        /// </summary>
        public static UiTheme Modern()
        {
            UiTheme t = Light();
            t.LabelColor = new SKColor(48, 65, 86);
            t.ValueColor = new SKColor(26, 42, 60);
            // HandyControl 风格主题蓝：比原来的 Tailwind blue-600 更亮、更饱和，
            // 勾选框/竖条/箭头/焦点环统一取它，整体从"冷淡灰"转成"明快蓝"。
            t.AccentColor = new SKColor(33, 150, 243);
            t.CaretColor = new SKColor(26, 42, 60);
            t.FocusColor = new SKColor(33, 150, 243);
            t.SelectionColor = new SKColor(225, 240, 254);
            t.GridLineColor = new SKColor(226, 232, 240);
            t.PanelColor = new SKColor(252, 253, 255);
            t.RowStripeColor = new SKColor(250, 251, 253);
            t.RowHoverColor = new SKColor(241, 245, 249);
            t.PopupBgColor = new SKColor(255, 255, 255);
            t.PassColor = new SKColor(22, 163, 74);
            t.FailColor = new SKColor(220, 38, 38);
            t.UnknownColor = new SKColor(148, 163, 184);

            t.ModernChrome = true;
            t.CornerRadius = 8f;
            t.WindowBgColor = new SKColor(248, 250, 252);
            t.ToolbarBgColor = new SKColor(243, 246, 251);
            t.ToolbarBorderColor = new SKColor(226, 232, 240);
            t.ToolbarButtonBgColor = new SKColor(255, 255, 255);
            t.ToolbarButtonActiveBgColor = new SKColor(219, 234, 254);
            t.ToolbarButtonTextColor = new SKColor(71, 85, 105);
            t.GroupHeaderBgColor = new SKColor(240, 247, 255);
            t.GroupHeaderChipColor = new SKColor(207, 230, 253);
            t.StatusBgColor = new SKColor(248, 250, 252);
            t.StatusTextColor = new SKColor(100, 116, 139);
            t.RowSeparatorColor = new SKColor(241, 245, 249);

            // 组件状态层：静止态几乎无框，hover / active / focus / disabled 各自有色。
            // Surface / DisabledSurface 三通道都 >247，铺到行区也不会给"空白带零墨"添墨。
            t.SurfaceColor = new SKColor(255, 255, 255);
            t.BorderSubtleColor = new SKColor(226, 232, 240);
            t.BorderStrongColor = new SKColor(148, 163, 184);
            t.TextSecondaryColor = new SKColor(100, 116, 139);
            t.TextDisabledColor = new SKColor(148, 163, 184);
            t.StateHoverColor = new SKColor(241, 245, 251);
            t.StateActiveColor = new SKColor(219, 234, 254);
            t.StateFocusRingColor = new SKColor(37, 99, 235, 70);
            t.StateDisabledSurfaceColor = new SKColor(248, 250, 252);
            t.ElevationShadowColor = new SKColor(15, 23, 42, 28);
            t.SectionTitleColor = new SKColor(15, 23, 42);
            t.SectionAccentColor = t.AccentColor;
            t.SectionTitleFontSize = 16f;
            t.CaptionFontSize = 11f;
            return t;
        }
    }
}
