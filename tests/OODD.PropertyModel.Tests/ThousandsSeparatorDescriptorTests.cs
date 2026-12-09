// 千分位特性的描述符透传验收。
//
// 验的是"元数据有没有真的落到描述符上"：反射属性、反射字段、外部契约三条来路都要认，
// 没标特性的默认关，显式 false 能覆盖。编辑器侧的显示/写回行为在 OODD.Ui.Tests 与
// OODD.PropertyGrid.Tests 里验，这里只钉描述符这一层。

using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>千分位特性 → 描述符的透传用例。</summary>
    public sealed class ThousandsSeparatorDescriptorTests
    {
        private sealed class GroupedModel
        {
            [ThousandsSeparator]
            public int Bytes { get; set; } = 1234567;

            [ThousandsSeparator(false)]
            public int ExplicitOff { get; set; } = 1234567;

            public int Plain { get; set; } = 1234567;

            [ThousandsSeparator]
            public long Field = 7654321;
        }

        private sealed class ContractModel
        {
            public int Amount { get; set; }
            public int Plain { get; set; }
        }

        [Fact]
        public void 特性透到描述符_属性与字段都认()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GroupedModel());

            Assert.True(Find(descriptors, "Bytes").UseThousandsSeparators);
            Assert.True(Find(descriptors, "Field").UseThousandsSeparators);
        }

        [Fact]
        public void 没标特性的属性默认关()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GroupedModel());

            // 正对照的反面：同一模型里标了的为真（上一条），没标的必须为假——
            // 默认若是真，这条立刻炸，证明默认值确实是关。
            Assert.False(Find(descriptors, "Plain").UseThousandsSeparators);
        }

        [Fact]
        public void 显式false能覆盖()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GroupedModel());

            Assert.False(Find(descriptors, "ExplicitOff").UseThousandsSeparators);
        }

        [Fact]
        public void 外部契约路径也透传千分位()
        {
            var provider = new SchemaPropertySourceProvider();
            provider.Register(typeof(ContractModel), new[]
            {
                new PropertySchemaEntry(
                    "amount", typeof(int), displayName: "金额", useThousandsSeparators: true,
                    getter: o => ((ContractModel)o).Amount,
                    setter: (o, v) => ((ContractModel)o).Amount = (int)(v ?? 0)),
                new PropertySchemaEntry(
                    "plain", typeof(int), displayName: "普通",
                    getter: o => ((ContractModel)o).Plain,
                    setter: (o, v) => ((ContractModel)o).Plain = (int)(v ?? 0)),
            });

            var builder = new DescriptorBuilder(provider);
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new ContractModel());

            PropertyDescriptor amount = Find(descriptors, "amount");
            Assert.Equal(PropertyDescriptorOrigin.Registry, amount.Origin);
            Assert.True(amount.UseThousandsSeparators);

            // 负对照：契约里没开的那条默认关。
            Assert.False(Find(descriptors, "plain").UseThousandsSeparators);
        }

        private static PropertyDescriptor Find(IReadOnlyList<PropertyDescriptor> descriptors, string name)
        {
            for (int i = 0; i < descriptors.Count; i++)
            {
                if (descriptors[i].MatchesName(name)) return descriptors[i];
            }

            throw new Xunit.Sdk.XunitException("找不到描述符 " + name);
        }
    }
}