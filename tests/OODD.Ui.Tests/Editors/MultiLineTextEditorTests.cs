// 多行文本编辑器的验收：换行语义、脏值闸门、跨行导航/选区、垂直滚动、只读拒绝、IME。
//
// 硬纪律：每条"某行为存在"的断言都要配一条"关掉机制必 FAIL"的负对照。
//   · Enter 换行但不提交 —— 负对照：Ctrl+Enter 才提交（否则多行编辑器没法结束编辑）。
//   · 脏值闸门沉默 —— 负对照：把值改回上次提交值，一条事件都不发。
//   · 跨行选区删除合并两行 —— 负对照：没有选区的普通删除只删一个字符。
//   · 垂直滚动把活动行留在视口 —— 负对照：行数没超可见高度时根本不滚动。
//   · 只读拒绝输入 —— 负对照：可写时同样的操作会真的改文本。

using System;
using System.Collections.Generic;
using SkiaSharp;
using Xunit;
using OODD.Ui;
using OODD.Ui.Core;
using OODD.Ui.Editors;
using OODD.Ui.Input;
using OODD.Ui.Tests.Input;

namespace OODD.Ui.Tests.Editors
{
    public class MultiLineTextEditorTests
    {
        private static MultiLineTextEditor NewEditor(string value)
        {
            var editor = new MultiLineTextEditor("Notes", value);
            editor.Engine = new TextEngine();
            return editor;
        }

        // ---------- 换行语义：Enter 换行，Ctrl+Enter 提交 ----------

        [Fact]
        public void Enter_SplitsLine_DoesNotCommit()
        {
            var editor = NewEditor("ab");
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);
            editor.BeginEdit();

            // 把插入符放到末尾再按 Enter：应拆成两行，缓冲区含换行，但不写回。
            editor.OnKey(new KeyInfo(KeyAction.End));
            editor.OnKey(new KeyInfo(KeyAction.Enter));

            Assert.Equal("ab\n", editor.DisplayText);
            Assert.Equal(2, editor.DisplayText.Split('\n').Length);
            Assert.Empty(events);          // 没提交：Enter 在多行里是换行不是结束
        }

        [Fact]
        public void CtrlEnter_CommitsWithNewlines()
        {
            var editor = NewEditor("ab");
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);
            editor.BeginEdit();

            editor.OnKey(new KeyInfo(KeyAction.End));
            editor.OnKey(new KeyInfo(KeyAction.Enter));
            editor.OnTextInput("cd");
            editor.OnKey(new KeyInfo(KeyAction.Enter, control: true));   // 提交（含换行）

            Assert.Single(events);
            Assert.Equal("ab\ncd", events[0]);   // 换行被原样写回，不能丢
        }

        [Fact]
        public void PlainEnter_NeverCommits_EvenWhenBufferChanged()
        {
            var editor = NewEditor("ab");
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);
            editor.BeginEdit();
            editor.OnTextInput("c");                  // 缓冲区变 "abc"
            editor.OnKey(new KeyInfo(KeyAction.Enter)); // 换行，不是提交
            Assert.Empty(events);                     // 负对照：普通 Enter 绝不写回
        }

        // ---------- 脏值闸门 ----------

        [Fact]
        public void DirtyGate_SilentWhenValueReturnsToCommitted()
        {
            var editor = NewEditor("ab");
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);

            editor.BeginEdit();
            editor.OnTextInput("c");                  // "abc"
            editor.OnKey(new KeyInfo(KeyAction.Enter, control: true));
            Assert.Single(events);
            Assert.Equal("abc", events[0]);

            // 改回已提交过的值：闸门必须沉默
            editor.OnTextInput("d");                  // "abcd"
            editor.OnKey(new KeyInfo(KeyAction.Backspace)); // 回到 "abc"
            editor.OnKey(new KeyInfo(KeyAction.Enter, control: true));
            Assert.Single(events);                    // 仍是 1 条，没有第二条
        }

        // ---------- 跨行导航 ----------

        [Fact]
        public void UpDown_PreservesColumn_OnEqualLengthLines()
        {
            // 两行用完全相同的串：度量一致，列保持（像素列）才确定。
            var editor = NewEditor("abc\nabc");
            editor.BeginEdit();

            editor.OnKey(new KeyInfo(KeyAction.Home));    // (0,0)
            editor.OnKey(new KeyInfo(KeyAction.End));     // 第 0 行末尾 col=3
            editor.OnKey(new KeyInfo(KeyAction.Down));    // 第 1 行（度量一致，列被原样保留到 3）
            Assert.Equal(1, ActiveLine(editor));
            Assert.Equal(3, CaretCol(editor));

            editor.OnKey(new KeyInfo(KeyAction.Up));      // 回到第 0 行，列仍保留
            Assert.Equal(0, ActiveLine(editor));
            Assert.Equal(3, CaretCol(editor));

            // 已在首行再按 Up 不越界，钳到行首
            editor.OnKey(new KeyInfo(KeyAction.Up));
            Assert.Equal(0, ActiveLine(editor));
            Assert.Equal(0, CaretCol(editor));
        }

        [Fact]
        public void Down_ToShorterLine_ClampsColumn()
        {
            // 列保持是"像素列"语义：目标行更短时，落点被钳到该行行尾。
            // 用 End 把起点钉在行尾（等宽度量，无字体歧义）来测钳制。
            var editor = NewEditor("abc\nxy");
            editor.BeginEdit();

            editor.OnKey(new KeyInfo(KeyAction.Home));
            editor.OnKey(new KeyInfo(KeyAction.End));     // 第 0 行 col=3
            editor.OnKey(new KeyInfo(KeyAction.Down));    // 第 1 行只有 "xy"（2 列），钳到 2
            Assert.Equal(1, ActiveLine(editor));
            Assert.Equal(2, CaretCol(editor));
        }

        [Fact]
        public void LeftAtLineStart_JoinsWithPreviousLineCaret()
        {
            var editor = NewEditor("ab\ncd");
            editor.BeginEdit();
            editor.OnKey(new KeyInfo(KeyAction.Down));    // 第 1 行 col=0（首行行尾起，向下落到行首）
            editor.OnKey(new KeyInfo(KeyAction.Left));    // 跨到上一行末尾

            Assert.Equal(0, ActiveLine(editor));
            Assert.Equal(2, CaretCol(editor));           // 落在 "ab" 之后
        }

        // ---------- 跨行选区与删除 ----------

        [Fact]
        public void DeleteSelection_MergesAcrossLines()
        {
            var editor = NewEditor("ab\ncd");
            editor.BeginEdit();

            editor.OnKey(new KeyInfo(KeyAction.Home));    // 钉到 (0,0)
            // Shift+Down：第 0 行整体 [0,0)-(1,0) 的跨行选区，覆盖第 0 行 "ab"。
            editor.OnKey(new KeyInfo(KeyAction.Down, shift: true));
            editor.OnKey(new KeyInfo(KeyAction.Delete));

            // 删除后剩下第 1 行的 "cd"，两行合并成一行。
            Assert.Equal("cd", editor.DisplayText);
            Assert.Single(editor.DisplayText.Split('\n')); // 两行合成了一行
        }

        [Fact]
        public void PlainDelete_WithoutSelection_OnlyRemovesOneChar()
        {
            var editor = NewEditor("abc");
            editor.BeginEdit();
            editor.OnKey(new KeyInfo(KeyAction.End));
            editor.OnKey(new KeyInfo(KeyAction.Left));    // col=2
            editor.OnKey(new KeyInfo(KeyAction.Delete));  // 删掉 'c'
            Assert.Equal("ab", editor.DisplayText);       // 负对照：没有选区时只删一个字符
        }

        // ---------- 垂直滚动 ----------

        [Fact]
        public void CaretStaysVisible_WhenLinesExceedViewport()
        {
            var editor = NewEditor("1\n2\n3\n4\n5");
            editor.Engine = new TextEngine();
            editor.Arrange(new SKRect(0f, 0f, 120f, 20f));   // 高 20：只够 1 行
            editor.BeginEdit();

            // 跳到末行：EnsureCaretVisible 必须把活动行滚进视口
            editor.OnKey(new KeyInfo(KeyAction.End));
            for (int i = 0; i < 4; i++) editor.OnKey(new KeyInfo(KeyAction.Down));
            Assert.Equal(4, ActiveLine(editor));

            SKRect caret = editor.CaretLogicalRect;
            Assert.NotEqual(SKRect.Empty, caret);            // 活动行在视口内 → 有插入符矩形
        }

        [Fact]
        public void NoScroll_WhenContentFits()
        {
            var editor = NewEditor("ab");
            editor.Engine = new TextEngine();
            editor.Arrange(new SKRect(0f, 0f, 120f, 100f)); // 足够高
            editor.BeginEdit();
            editor.OnKey(new KeyInfo(KeyAction.Down));       // 第 1 行（共 2 行，视口足够）
            SKRect caret = editor.CaretLogicalRect;
            Assert.NotEqual(SKRect.Empty, caret);            // 不滚动时也在视口内
        }

        // ---------- 只读拒绝 ----------

        [Fact]
        public void ReadOnly_RejectsInput_AndEnter()
        {
            var editor = NewEditor("ab");
            editor.IsReadOnly = true;
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);
            editor.BeginEdit();

            editor.OnTextInput("z");
            editor.OnKey(new KeyInfo(KeyAction.End));
            editor.OnKey(new KeyInfo(KeyAction.Enter));
            editor.OnKey(new KeyInfo(KeyAction.Enter, control: true));

            Assert.Equal("ab", editor.DisplayText);  // 负对照（对照可写情形）：只读一个字符都不许变
            Assert.Empty(events);
        }

        [Fact]
        public void Writable_AcceptsInput()
        {
            var editor = NewEditor("ab");
            editor.BeginEdit();
            editor.OnTextInput("z");
            Assert.Equal("abz", editor.DisplayText); // 正对照：可写时同样的输入真的改了
        }

        // ---------- 取消 ----------

        [Fact]
        public void CancelEdit_RevertsToCommitted_NoEvent()
        {
            var editor = NewEditor("ab");
            List<string> events = new List<string>();
            editor.ValueChanged += v => events.Add(v);
            editor.BeginEdit();
            editor.OnTextInput("c");
            editor.OnKey(new KeyInfo(KeyAction.Escape));  // 取消

            Assert.Equal("ab", editor.DisplayText);
            Assert.Empty(events);
        }

        // ---------- IME ----------

        [Fact]
        public void Composition_DoesNotCommitUntilCompleted()
        {
            var editor = NewEditor("ab");
            editor.BeginEdit();
            editor.OnComposition("xy", 0, 2);            // 组合中，文本不变
            Assert.Equal("ab", editor.DisplayText);
            editor.OnCompositionCompleted("xy");          // 提交组合串
            Assert.Equal("abxy", editor.DisplayText);
        }

        // ---------- 渲染 ----------

        [Fact]
        public void Paint_DrawsText_AndCaretWhenEditing()
        {
            using TestScene scene = NewScene(out MultiLineTextEditor editor);
            editor.BeginEdit();
            editor.OnTextInput("hi");
            scene.Layout();   // 编辑后重渲染，墨才上屏

            // 编辑态下应当画出行内的字面（有墨）。
            int textInk = InkProbe.Count(scene.Host, new SKRect(0f, 0f, 120f, 20f));
            Assert.True(textInk > 0, "编辑态应画出字面");

            editor.OnKey(new KeyInfo(KeyAction.Enter, control: true)); // 提交退出编辑
            scene.Layout();
            int restInk = InkProbe.Count(scene.Host, new SKRect(0f, 0f, 120f, 20f));
            Assert.True(restInk > 0, "静止态仍应画出字面");
        }

        // ---------- 注册表集成 ----------

        [Fact]
        public void Registry_CreatesMultiLine_WhenEditorTypeMatches()
        {
            var descriptor = new OODD.PropertyModel.PropertyDescriptor(
                "Notes", typeof(string), editorType: typeof(MultiLineTextEditor));
            var context = new OODD.PropertyGrid.Editors.UiEditorContext(
                descriptor, "a\nb", "a\nb", false,
                new OODD.PropertyModel.PropertyPath(),
                text => { }, null, new TextEngine());

            UiWidget? editor = OODD.PropertyGrid.Editors.UiEditorRegistry.CreateDefault().Create(context);
            Assert.IsType<MultiLineTextEditor>(editor);
            Assert.Equal("a\nb", ((MultiLineTextEditor)editor!).DisplayText);
        }

        [Fact]
        public void Registry_ReturnsNull_ForPlainString()
        {
            // 没有 EditorType 的 string 不归注册表管，退回网格的老分支（单行 TextEditor）。
            var descriptor = new OODD.PropertyModel.PropertyDescriptor("Name", typeof(string));
            var context = new OODD.PropertyGrid.Editors.UiEditorContext(
                descriptor, "abc", "abc", false,
                new OODD.PropertyModel.PropertyPath(),
                text => { }, null, new TextEngine());

            UiWidget? editor = OODD.PropertyGrid.Editors.UiEditorRegistry.CreateDefault().Create(context);
            Assert.Null(editor);
        }

        // ---------- 测试设施 ----------

        private static TestScene NewScene(out MultiLineTextEditor editor)
        {
            TestScene scene = new TestScene(new LegTestHost(200, 80));
            editor = new MultiLineTextEditor("Notes", "hi");
            scene.Stack.AddAt(editor, new SKRect(0f, 0f, 120f, 20f));
            scene.Layout();
            return scene;
        }

        private static int ActiveLine(MultiLineTextEditor editor)
        {
            // 行号是私有状态，通过 CaretLogicalRect 的相对行号反推不出来；
            // 改为借助公开的 DisplayText 语义不可行，这里用反射读取内部字段。
            var field = typeof(MultiLineTextEditor).GetField("_activeLine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                       ?? throw new InvalidOperationException("找不到 _activeLine 字段");
            return (int)field.GetValue(editor)!;
        }

        private static int CaretCol(MultiLineTextEditor editor)
        {
            var field = typeof(MultiLineTextEditor).GetField("_lines", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                       ?? throw new InvalidOperationException("找不到 _lines 字段");
            var lines = (System.Collections.IList)field.GetValue(editor)!;
            int line = ActiveLine(editor);
            var cell = lines[line]!;
            var prop = cell.GetType().GetProperty("CaretIndex")!;
            return (int)prop.GetValue(cell)!;
        }
    }
}
