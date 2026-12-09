// 编辑闭环：点进格子 → 打字 → 回车，真的写回模型。
//
// 这一组是"宿主接对了"的最终证据：前面那些矩形、按钮、键码都只是在证明翻译没错，
// 而翻译没错不等于用户改得了值。这里走的是完整一条路——
//   指针按下/抬起（A 层原样交给内核，坐标不再换算一次）
//   → 正文（ImeText，Uno 这一腿的唯一正文通道：隐藏原生代理的 TextChanged 转成的正文）
//   → 回车（KeyAction.Enter 经基座 Root.OnKeyDown 进内核）
//   → 模型属性真的变了。
//
// 三条纪律的落点：
//   · 期望值现场量取：初始值读的就是 harness 构造时那同一个 DeviceModel；
//   · 反证配正对照：Escape 那条"没写进去"必须有旁边那条"写进去了"，
//     而且两条都在同一个测试台上、用同一套打字动作，只差最后一个键；
//   · 断言必须能失败：所以先断言"回车之前模型还是旧值"，
//     否则"回车之后是新值"可能只是打字那一步就顺手提交了。

using System;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using Xunit;

namespace OODD.Ui.Hosts.Uno.Tests
{
    public sealed class EditingCommitTests
    {
        /// <summary>
        /// 正对照：点进"名称"的值格，打字，再按回车 → 模型的 Name 真的变了，
        /// 而且变得包含打进去的那几个字符；网格行投影里的值同步跟上。
        /// </summary>
        [Fact]
        public void 打字之后回车把值写回模型()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int rowIndex = HarnessRowOfName(harness, model);
            string original = model.Name;
            const string typed = "Q7";

            harness.ClickValueCell(rowIndex);

            // 回车之前不许已经落盘：这一条让下面那条"落盘了"真的有区分力。
            Assert.Equal(original, model.Name);

            harness.Host.ImeText(typed);
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));

            Assert.NotEqual(original, model.Name);
            Assert.True(model.Name.Contains(typed),
                "回车后的值是 \"" + model.Name + "\"，里面没有打进去的 \"" + typed + "\"");
            Assert.Equal(model.Name, harness.Grid.Rows[rowIndex].Value as string);
        }

        /// <summary>
        /// 反证：同样点进去、同样打字，但按 Escape → 值必须原封不动。
        /// 这一条挡住"键入即提交"的实现：那种实现下输入法候选期间就会改模型，
        /// 用户取消组合等于改了一半的值。
        /// </summary>
        [Fact]
        public void 反证_按Esc不写回模型()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int rowIndex = HarnessRowOfName(harness, model);
            string original = model.Name;

            harness.ClickValueCell(rowIndex);
            harness.Host.ImeText("Q7");
            harness.Host.KeyDown(new KeyInfo(KeyAction.Escape));

            Assert.Equal(original, model.Name);

            // 正对照在同一个测试台上：同一个格子换最后一个键就能落盘。
            harness.ClickValueCell(rowIndex);
            harness.Host.ImeText("Q7");
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));
            Assert.NotEqual(original, model.Name);
        }

        /// <summary>
        /// 输入法那条路也要能落盘：组合串上屏（ImeCommit）之后再回车，
        /// 模型收到的是上屏的正文，不是还挂着的组合串。
        /// </summary>
        [Fact]
        public void 组合提交的正文进得了模型()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int rowIndex = HarnessRowOfName(harness, model);
            string original = model.Name;

            harness.ClickValueCell(rowIndex);
            harness.Host.ImeComposition("ni", 2);
            harness.Host.ImeCommit("你");
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));

            Assert.NotEqual(original, model.Name);
            Assert.True(model.Name.Contains("你"),
                "回车后的值是 \"" + model.Name + "\"，组合上屏的 \"你\" 没进去");

            // 上屏串不会双写：组合结束后内核里不该还留着拼音。
            Assert.False(harness.Host.IsComposing, "提交之后组合态还挂着");
        }

        /// <summary>
        /// 复选格不吃正文这一套：它由点击翻转，不是由打字写。
        /// 反证——往复选格里灌正文再回车，这一格的值不该跟着变。
        /// 正对照就在同一个测试台的前半段：同一次点击本身要把值翻过去，
        /// 否则"没变"只是因为整条路死了。
        /// </summary>
        [Fact]
        public void 复选格由点击翻转_正文改不了它()
        {
            var model = new DeviceModel();
            using UnoHarness harness = new UnoHarness(model);
            harness.Render();

            int boolRow = harness.RowIndexOfValueType(typeof(bool));
            Assert.True(boolRow >= 0, "样例模型里没有布尔类型的属性");

            bool before = (bool)harness.Grid.Rows[boolRow].Value!;
            harness.ClickValueCell(boolRow);
            bool afterClick = (bool)harness.Grid.Rows[boolRow].Value!;
            Assert.NotEqual(before, afterClick);

            // 正对照成立之后，反证才有意义：灌正文 + 回车，值必须还停在 afterClick。
            string afterClickText = afterClick.ToString();
            harness.Host.ImeText("false");
            harness.Host.KeyDown(new KeyInfo(KeyAction.Enter));

            Assert.Equal(afterClickText, harness.Grid.Rows[boolRow].Value?.ToString());
            Assert.Equal(afterClick, (bool)harness.Grid.Rows[boolRow].Value!);
        }

        // ------------------------------------------------------------ 工具

        /// <summary>
        /// 现场定位"名称"那一格：值当前等于模型的 Name，且编辑器是可写文本格。
        /// </summary>
        /// <remarks>
        /// 判据取自身，不写行号——行序受分类/分组/展开状态影响。
        /// 只读的设备编号那格虽然也是字符串，会被"当前值 == Name"和"编辑器可写"两道一起排除掉。
        /// </remarks>
        /// <param name="harness">测试台。</param>
        /// <param name="model">被承载的模型。</param>
        /// <returns>行下标。</returns>
        private static int HarnessRowOfName(UnoHarness harness, DeviceModel model)
        {
            int rowIndex = harness.RowIndexOfEditableValue(model.Name);
            Assert.True(rowIndex >= 0, "行投影里找不到可编辑的名称那一格");
            return rowIndex;
        }
    }
}
