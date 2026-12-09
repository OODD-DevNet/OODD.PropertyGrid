using System;
using Xunit;

namespace OODD.PropertyModel.Tests
{
    /// <summary>路径寻址：段种类、结构相等、文本往返、前缀关系。</summary>
    public sealed class PathAddressingTests
    {
        [Fact]
        public void 名字段下标段键段互不混淆()
        {
            PathSegment name = PathSegment.ForName("Items");
            PathSegment index = PathSegment.ForIndex(3);
            PathSegment key = PathSegment.ForKey("k1");

            Assert.True(name.IsName);
            Assert.True(index.IsIndex);
            Assert.True(key.IsKey);
            Assert.False(name.Equals(index));
            Assert.False(index.Equals(key));
            Assert.False(key.Equals(name));
            Assert.Equal(name, PathSegment.ForName("Items"));
            Assert.Equal(index, PathSegment.ForIndex(3));
            Assert.Equal(key, PathSegment.ForKey("k1"));
        }

        [Fact]
        public void 路径文本可往返且结构相等()
        {
            PropertyPath path = PropertyPath.Root
                .AppendName("Items")
                .AppendIndex(2)
                .AppendKey("k1");

            string text = path.ToString();
            PropertyPath parsed = PropertyPath.Parse(text);

            Assert.Equal(path, parsed);
            Assert.Equal(path.GetHashCode(), parsed.GetHashCode());
            Assert.True(PropertyPath.TryParse(text, out PropertyPath? tryParsed));
            Assert.Equal(path, tryParsed);
        }

        [Fact]
        public void 前缀与祖先关系按段数区分()
        {
            PropertyPath parent = PropertyPath.Root.AppendName("A").AppendName("B");
            PropertyPath child = parent.AppendIndex(0);

            Assert.True(parent.IsPrefixOf(child));
            Assert.True(parent.IsAncestorOf(child));
            Assert.False(child.IsPrefixOf(parent));
            Assert.False(child.IsAncestorOf(parent));
            Assert.False(parent.IsAncestorOf(parent));
            Assert.Equal(PropertyPath.Root, parent.Parent.Parent);
        }
    }
}
