using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 属性树中的一个节点。节点按路径定位，父指针只用于展示与回环检测，不参与读写。
    /// </summary>
    public sealed class PropertyNode
    {
        internal PropertyNode(PropertyPath path, string displayName, PropertyDescriptor? descriptor, object? value, PropertyNode? parent, int depth)
        {
            Path = path;
            DisplayName = displayName;
            Descriptor = descriptor;
            Value = value;
            Parent = parent;
            Depth = depth;
        }

        /// <summary>节点路径。</summary>
        public PropertyPath Path { get; }

        /// <summary>显示名。</summary>
        public string DisplayName { get; }

        /// <summary>描述符，没有时说明该节点不是属性（例如字典项）。</summary>
        public PropertyDescriptor? Descriptor { get; }

        /// <summary>节点当前值。</summary>
        public object? Value { get; internal set; }

        /// <summary>父节点。</summary>
        public PropertyNode? Parent { get; }

        /// <summary>深度，根为 0。</summary>
        public int Depth { get; }

        /// <summary>是否有子节点。</summary>
        public bool IsExpandable { get; internal set; }

        /// <summary>是否已展开。</summary>
        public bool IsExpanded { get; internal set; }

        /// <summary>是否是引用回环节点。</summary>
        public bool IsCycle { get; internal set; }

        /// <summary>回环指向的祖先路径，可用于"点击跳转"。</summary>
        public PropertyPath? CycleTargetPath { get; internal set; }

        /// <summary>是否因为深度上限停止展开。</summary>
        public bool IsDepthLimited { get; internal set; }

        /// <summary>是否因为路径长度上限停止展开。</summary>
        public bool IsPathLimited { get; internal set; }

        /// <summary>子节点是否因为数量上限被截断。</summary>
        public bool IsTruncated { get; internal set; }

        /// <summary>子节点。</summary>
        public IReadOnlyList<PropertyNode> Children { get; internal set; } = Array.Empty<PropertyNode>();

        /// <summary>子节点是否已物化。</summary>
        public bool IsMaterialized { get; internal set; }

        /// <summary>是否有值。</summary>
        public bool HasValue => Value != null;

        /// <summary>返回节点的简短表示。</summary>
        public override string ToString()
        {
            return Path + " = " + (Value?.ToString() ?? "null");
        }
    }
}
