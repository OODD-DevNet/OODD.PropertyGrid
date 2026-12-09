using System;
using System.Collections.Generic;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>
    /// AddProvider 的缓存失效：GetDescriptors 按类型缓存，登记契约必须把旧缓存清掉。
    /// 否则"给第三方类型打补丁"只在类型还没被看过时生效——先查后补这个正常时序
    /// 拿到的永远是补丁前的反射旧值，补丁就成了空话。
    /// </summary>
    public sealed class ProviderCacheInvalidationTests
    {
        private sealed class PlainModel
        {
            public string Title { get; set; } = "";
        }

        private sealed class PatchProvider : IPropertySourceProvider
        {
            public bool CanDescribe(Type type)
            {
                return type == typeof(PlainModel);
            }

            public IReadOnlyList<PropertySchemaEntry> Describe(Type type)
            {
                return new[]
                {
                    new PropertySchemaEntry(
                        "title",
                        typeof(string),
                        externalName: "标题",
                        displayName: "契约显示名",
                        getter: o => ((PlainModel)o).Title,
                        setter: (o, v) => ((PlainModel)o).Title = (string?)v ?? ""),
                };
            }
        }

        [Fact]
        public void 先查后补_补上来的契约不被旧缓存挡住()
        {
            var builder = new DescriptorBuilder();

            // 先按反射建一次缓存：类型已被看过，这就是"旧缓存"的来源。
            IReadOnlyList<PropertyDescriptor> before = builder.GetDescriptors(new PlainModel());
            // 正对照：补丁之前确实是反射档——等下断言换成 Registry 档才有区分度。
            Assert.Equal(PropertyDescriptorOrigin.Reflection, Find(before, "Title").Origin);
            Assert.Null(before[0].ExternalName);

            builder.AddProvider(new PatchProvider());

            IReadOnlyList<PropertyDescriptor> after = builder.GetDescriptors(new PlainModel());
            PropertyDescriptor patched = Find(after, "title");
            // 区分性断言：缓存不清，这里仍是 Reflection 档、属性名仍是 Title。
            Assert.Equal(PropertyDescriptorOrigin.Registry, patched.Origin);
            Assert.Equal("契约显示名", patched.DisplayName);
            Assert.Equal("标题", patched.ExternalName);
        }

        [Fact]
        public void 先补后查_契约直接生效_且路径读写走契约委托()
        {
            var builder = new DescriptorBuilder();
            builder.AddProvider(new PatchProvider());

            PlainModel model = new PlainModel { Title = "甲" };
            ValueAccessor accessor = new ValueAccessor(model, builder);

            PropertyPath path = PropertyPath.Parse("title");
            Assert.Equal("甲", Assert.IsType<string>(accessor.GetValue(path)));
            accessor.SetValue(path, "乙");
            Assert.Equal("乙", model.Title);
        }

        private static PropertyDescriptor Find(IReadOnlyList<PropertyDescriptor> descriptors, string name)
        {
            for (int i = 0; i < descriptors.Count; i++)
            {
                if (descriptors[i].MatchesName(name))
                {
                    return descriptors[i];
                }
            }

            throw new Xunit.Sdk.XunitException("找不到描述符 " + name);
        }
    }
}
