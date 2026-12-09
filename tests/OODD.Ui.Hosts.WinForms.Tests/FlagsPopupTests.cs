// flags（位组合）弹层在宿主腿上的接线验收。
//
// 这一条守的是三条新加的接线：
//   1. 锚点下标：flags 行也要能定位到"用户点的是哪一格"；
//   2. 勾选语义：重量层点一项走 SelectPopupItem → 内容.SelectItem，
//      对复选列表来说那是"切换这一位"，不是"整值替换"；
//   3. 收层语义：勾完一位弹层**不收**（用户还要接着勾下一位），
//      但点外面/ESC 那三条关闭路径必须照收不误。
//
// 负对照都配齐：普通枚举仍然选完即收；取消勾选只去掉那一位。

using System;
using System.Collections.Generic;
using OODD.PropertyGrid.Samples;
using OODD.Ui;
using OODD.Ui.Core;
using Xunit;

namespace OODD.Ui.Hosts.WinForms.Tests
{
    /// <summary>flags 弹层的宿主腿验收。</summary>
    public sealed class FlagsPopupTests
    {
        /// <summary>找出候选文本里属于某个成员的那一项的下标。</summary>
        private static int IndexOfMember(IReadOnlyList<string> items, string member)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].EndsWith(member, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>
        /// flags 行点开弹层：请求带锚点，候选项带勾选标记。
        /// </summary>
        [Fact]
        public void 点flags行会发出带锚点的弹层请求且候选项带勾选标记()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(AccessRights));
            Assert.True(rowIndex >= 0, "样例模型里没有 flags 属性行");

            harness.ClickValueCell(rowIndex);

            Assert.Single(harness.PopupRequests);
            PopupRequest request = harness.PopupRequests[0];
            Assert.Equal(rowIndex, request.OwnerCellIndex);

            // 勾选标记是纯文本前缀：重量层由宿主按 Items 自己画，
            // 前缀在文本里，宿主一个字都不用改就能画出勾选标记。
            IReadOnlyList<string> items = request.Items;
            Assert.Equal(Enum.GetNames(typeof(AccessRights)).Length, items.Count);
            Assert.True(IndexOfMember(items, "Read") >= 0);
            Assert.Contains(items, s => s.StartsWith("[x]", StringComparison.Ordinal));   // 初始值里有 Read
            Assert.Contains(items, s => s.StartsWith("[ ]", StringComparison.Ordinal));   // 也有没勾上的
        }

        /// <summary>
        /// 勾一位：写回模型，别的位原样保留，弹层保持打开。
        /// </summary>
        [Fact]
        public void 勾一位会写回模型且弹层保持打开()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(AccessRights));
            Assert.True(rowIndex >= 0, "样例模型里没有 flags 属性行");

            AccessRights before = model.Rights;
            harness.ClickValueCell(rowIndex);
            Assert.Single(harness.PopupRequests);

            IReadOnlyList<string> items = harness.PopupRequests[0].Items;
            int write = IndexOfMember(items, "Write");
            Assert.True(write >= 0, "候选项里没有 Write");

            Assert.True(harness.Host.SelectPopupItem(write));

            // 正对照：Write 位加上去了。
            Assert.True(model.Rights.HasFlag(AccessRights.Write));

            // 负对照：整值替换的写法会把别的位抹掉，这两条必 FAIL。
            Assert.True(model.Rights.HasFlag(AccessRights.Read));
            Assert.True(model.Rights.HasFlag(AccessRights.Execute));

            // 勾完一位弹层还开着：用户还要接着勾下一位。
            Assert.False(harness.Host.ClosePopupAfterSelect());
            Assert.True(harness.Host.Events.Popups.IsOpen);
        }

        /// <summary>
        /// 取消勾选：只去掉那一位。
        /// </summary>
        [Fact]
        public void 取消勾选只去掉那一位()
        {
            DeviceModel model = new DeviceModel();
            using WinFormsHarness harness = new WinFormsHarness(model);
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(AccessRights));
            Assert.True(rowIndex >= 0, "样例模型里没有 flags 属性行");

            harness.ClickValueCell(rowIndex);
            IReadOnlyList<string> items = harness.PopupRequests[0].Items;
            int read = IndexOfMember(items, "Read");
            Assert.True(read >= 0, "候选项里没有 Read");

            Assert.True(harness.Host.SelectPopupItem(read));

            // 负对照：清零的写法会把 Execute 一起没掉。
            Assert.False(model.Rights.HasFlag(AccessRights.Read));
            Assert.True(model.Rights.HasFlag(AccessRights.Execute));
        }

        /// <summary>
        /// 普通枚举仍然选完即收：flags 的"保持打开"不能蔓延到单选下拉上。
        /// </summary>
        [Fact]
        public void 普通枚举选完仍然收层()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(RunMode));
            Assert.True(rowIndex >= 0, "样例模型里没有枚举属性行");

            harness.ClickValueCell(rowIndex);
            Assert.Single(harness.PopupRequests);

            Assert.True(harness.Host.ClosePopupAfterSelect());
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }

        /// <summary>
        /// 点外面照样收：flags 的弹层不能关不掉。
        /// </summary>
        [Fact]
        public void 点外面照样收层()
        {
            using WinFormsHarness harness = new WinFormsHarness(new DeviceModel());
            harness.Host.HeavyPopupProvider = _ => true;
            harness.Render();

            int rowIndex = harness.RowIndexOfValueType(typeof(AccessRights));
            Assert.True(rowIndex >= 0, "样例模型里没有 flags 属性行");

            harness.ClickValueCell(rowIndex);
            Assert.True(harness.Host.Events.Popups.IsOpen);

            // 点在弹层之外：内核收层并吃掉这一次点击。
            harness.Host.PointerDown(5f, 5f, PointerButton.Primary);
            Assert.False(harness.Host.Events.Popups.IsOpen);
        }
    }
}
