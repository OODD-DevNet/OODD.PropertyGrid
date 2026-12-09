using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Dynamic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// 验收领域二：描述符来源（文档 6.2）。
    /// 每一档来源都要能看出来源落在 <see cref="PropertyDescriptorOrigin"/> 的哪一档上。
    /// </summary>
    public sealed class GapDescriptorSourceTests
    {
        [Fact]
        public void 反射特性来源被认出且各项取值都对()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GapReflectModel());

            PropertyDescriptor sized = Find(descriptors, "Sized");
            Assert.Equal(PropertyDescriptorOrigin.Reflection, sized.Origin);
            Assert.Equal("友好名", sized.DisplayName);
            Assert.Equal("一段说明文字", sized.Description);
            Assert.Equal("几何", sized.Category);
            Assert.Equal(7, Assert.IsType<int>(sized.DefaultValue));
            Assert.False(sized.IsReadOnly);

            PropertyDescriptor locked = Find(descriptors, "Locked");
            Assert.Equal(PropertyDescriptorOrigin.Reflection, locked.Origin);
            Assert.True(locked.IsReadOnly);

            // 编辑器来自特性。
            PropertyDescriptor converted = Find(descriptors, "Converted");
            Assert.Equal(PropertyDescriptorOrigin.Reflection, converted.Origin);
            Assert.Equal(typeof(GapMarkerEditor), converted.EditorType);

            // 排序号来自特性。
            PropertyDescriptor ordered = Find(descriptors, "Ordered");
            Assert.Equal(PropertyDescriptorOrigin.Reflection, ordered.Origin);
            Assert.Equal(5, ordered.Order);

            // 不可浏览的属性根本不出现。
            Assert.Null(builder.FindDescriptor(new GapReflectModel(), "Hidden"));
        }

        [Fact]
        public void 什么特性都没有的属性算反射来源()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GapReflectModel());

            PropertyDescriptor plain = Find(descriptors, "Plain");
            Assert.Equal(PropertyDescriptorOrigin.Reflection, plain.Origin);
            Assert.Equal("Plain", plain.DisplayName);
        }

        [Fact]
        public void DataAnnotations来源被认出且显示名不被属性名盖住()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GapAnnotatedModel());

            PropertyDescriptor amount = Find(descriptors, "Amount");
            Assert.Equal(PropertyDescriptorOrigin.DataAnnotations, amount.Origin);

            // 显示名来自 [Display]，不是属性名。
            Assert.Equal("注解显示名", amount.DisplayName);
            Assert.Equal("注解描述文字", amount.Description);
            Assert.True(amount.IsRequired);
            Assert.Equal(1, Assert.IsType<int>(amount.Minimum));
            Assert.Equal(10, Assert.IsType<int>(amount.Maximum));
            Assert.Equal(7, amount.Order);

            PropertyDescriptor named = Find(descriptors, "Named");
            Assert.Equal(PropertyDescriptorOrigin.DataAnnotations, named.Origin);
            Assert.Equal("仅注解名", named.DisplayName);
        }

        [Fact]
        public void 自定义类型描述符来源被认出且盖住反射显示名()
        {
            var builder = new DescriptorBuilder();
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(new GapCustomComponent());

            PropertyDescriptor title = Find(descriptors, "Title");
            Assert.Equal(PropertyDescriptorOrigin.TypeDescriptor, title.Origin);

            // 契约给的显示名优先于 CLR 上的 [DisplayName("反射名")]。
            Assert.Equal("契约显示名", title.DisplayName);
            Assert.Equal("契约描述文字", title.Description);
            Assert.Equal("契约分类", title.Category);

            PropertyDescriptor note = Find(descriptors, "Note");
            Assert.Equal(PropertyDescriptorOrigin.TypeDescriptor, note.Origin);
            Assert.Equal("备注显示名", note.DisplayName);
        }

        [Fact]
        public void 动态对象来源被认出且各实例的键集互不串味()
        {
            var builder = new DescriptorBuilder();

            var first = new ExpandoObject();
            IDictionary<string, object> firstMap = (IDictionary<string, object>)(object)first;
            firstMap["Alpha"] = 1;
            firstMap["Beta"] = "b";

            var second = new ExpandoObject();
            IDictionary<string, object> secondMap = (IDictionary<string, object>)(object)second;
            secondMap["Gamma"] = 3;

            IReadOnlyList<PropertyDescriptor> firstDescriptors = builder.GetDescriptors(first);
            IReadOnlyList<PropertyDescriptor> secondDescriptors = builder.GetDescriptors(second);

            Assert.Equal(2, firstDescriptors.Count);
            Assert.Single(secondDescriptors);

            PropertyDescriptor alpha = Find(firstDescriptors, "Alpha");
            Assert.Equal(PropertyDescriptorOrigin.Dynamic, alpha.Origin);
            Assert.Equal("Alpha", alpha.DisplayName);
            Assert.Equal(typeof(int), alpha.ValueType);

            // 第二个动态对象的键集不能被第一个的缓存带偏。
            PropertyDescriptor gamma = Find(secondDescriptors, "Gamma");
            Assert.Equal(PropertyDescriptorOrigin.Dynamic, gamma.Origin);
            Assert.Equal(typeof(int), gamma.ValueType);
        }

        [Fact]
        public void 注册表来源优先于反射且只给出契约里的条目()
        {
            var provider = new SchemaPropertySourceProvider();
            provider.Register(
                typeof(GapContractTarget),
                new[]
                {
                    new PropertySchemaEntry(
                        "Internal",
                        typeof(int),
                        displayName: "契约显示名",
                        category: "契约分类",
                        getter: instance => ((GapContractTarget)instance).Internal,
                        setter: (instance, value) => ((GapContractTarget)instance).Internal = (int)(value ?? 0)),
                });

            var builder = new DescriptorBuilder(provider);
            var target = new GapContractTarget { Internal = 3, Unmentioned = 9 };
            IReadOnlyList<PropertyDescriptor> descriptors = builder.GetDescriptors(target);

            // 契约命中时只走契约这一档，反射那一档不参与。
            PropertyDescriptor internalValue = Find(descriptors, "Internal");
            Assert.Equal(PropertyDescriptorOrigin.Registry, internalValue.Origin);
            Assert.Equal("契约显示名", internalValue.DisplayName);
            Assert.Equal("契约分类", internalValue.Category);

            // 契约没提的属性不出现。
            Assert.Null(builder.FindDescriptor(target, "Unmentioned"));

            // 读写走契约给的委托，不依赖反射。
            var accessor = new ValueAccessor(target, builder);
            PropertyPath path = PropertyPath.Root.AppendName("Internal");
            Assert.Equal(3, accessor.GetValue(path));
            accessor.SetValue(path, 11);
            Assert.Equal(11, target.Internal);
        }

        [Fact]
        public void 反射来源与注册表来源命中同名属性时注册表优先()
        {
            var provider = new SchemaPropertySourceProvider();
            provider.Register(
                typeof(GapContractTarget),
                new[]
                {
                    new PropertySchemaEntry(
                        "Internal",
                        typeof(int),
                        displayName: "契约显示名",
                        getter: instance => ((GapContractTarget)instance).Internal,
                        setter: (instance, value) => ((GapContractTarget)instance).Internal = (int)(value ?? 0)),
                });

            var builder = new DescriptorBuilder(provider);
            var target = new GapContractTarget();

            // 同一个类型上，契约的显示名赢过 CLR 上的 [DisplayName("反射名")]。
            PropertyDescriptor? descriptor = builder.FindDescriptor(target, "Internal");
            Assert.NotNull(descriptor);
            Assert.Equal(PropertyDescriptorOrigin.Registry, descriptor!.Origin);
            Assert.Equal("契约显示名", descriptor.DisplayName);

            // 阳性对照：不注册契约时，同一个属性落到反射那一档。
            var plain = new DescriptorBuilder().FindDescriptor(target, "Internal");
            Assert.NotNull(plain);
            Assert.Equal(PropertyDescriptorOrigin.Reflection, plain!.Origin);
            Assert.Equal("反射名", plain.DisplayName);
        }

        private static PropertyDescriptor Find(IReadOnlyList<PropertyDescriptor> descriptors, string name)
        {
            for (int i = 0; i < descriptors.Count; i++)
            {
                if (string.Equals(descriptors[i].Name, name, StringComparison.Ordinal))
                {
                    return descriptors[i];
                }
            }

            throw new Xunit.Sdk.XunitException("描述符集合里没有名为 " + name + " 的条目。");
        }
    }
}
