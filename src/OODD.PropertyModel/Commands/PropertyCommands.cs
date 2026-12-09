using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 一次写回产生的值变更。撤销栈的基本单位。
    /// </summary>
    public sealed class PropertyValueChange
    {
        /// <summary>创建变更。</summary>
        /// <param name="path">发生变化的路径。</param>
        /// <param name="oldValue">旧值。</param>
        /// <param name="newValue">新值。</param>
        public PropertyValueChange(PropertyPath path, object? oldValue, object? newValue)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            OldValue = oldValue;
            NewValue = newValue;
        }

        /// <summary>发生变化的路径。</summary>
        public PropertyPath Path { get; }

        /// <summary>旧值。</summary>
        public object? OldValue { get; }

        /// <summary>新值。</summary>
        public object? NewValue { get; }

        /// <summary>返回变更的简短表示。</summary>
        public override string ToString()
        {
            return Path + ": " + OldValue + " -> " + NewValue;
        }
    }

    /// <summary>可撤销的命令。</summary>
    public interface IPropertyCommand
    {
        /// <summary>命令描述，用于撤销菜单与历史显示。</summary>
        string Description { get; }

        /// <summary>执行命令。</summary>
        void Apply();

        /// <summary>回退命令。</summary>
        void Revert();
    }

    /// <summary>写值命令。</summary>
    public sealed class PropertyValueCommand : IPropertyCommand
    {
        private readonly ValueAccessor _accessor;
        private readonly PropertyValueChange _change;

        /// <summary>创建命令。</summary>
        /// <param name="accessor">值访问器。</param>
        /// <param name="change">值变更。</param>
        /// <param name="description">命令描述。</param>
        public PropertyValueCommand(ValueAccessor accessor, PropertyValueChange change, string? description = null)
        {
            _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
            _change = change ?? throw new ArgumentNullException(nameof(change));
            Description = description ?? ("设置 " + change.Path);
        }

        /// <summary>命令描述。</summary>
        public string Description { get; }

        /// <summary>对应的值变更。</summary>
        public PropertyValueChange Change => _change;

        /// <summary>执行命令。</summary>
        public void Apply()
        {
            _accessor.SetValue(_change.Path, _change.NewValue);
        }

        /// <summary>回退命令。</summary>
        public void Revert()
        {
            _accessor.SetValue(_change.Path, _change.OldValue);
        }
    }

    /// <summary>结构变更命令。逆操作由算子现场捕获，因此重做与撤销走同一条路径。</summary>
    public sealed class StructureCommand : IPropertyCommand
    {
        private readonly Action _apply;
        private readonly Action _revert;

        /// <summary>创建命令。</summary>
        /// <param name="description">命令描述。</param>
        /// <param name="apply">执行动作。</param>
        /// <param name="revert">回退动作。</param>
        public StructureCommand(string description, Action apply, Action revert)
        {
            Description = description ?? throw new ArgumentNullException(nameof(description));
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
            _revert = revert ?? throw new ArgumentNullException(nameof(revert));
        }

        /// <summary>命令描述。</summary>
        public string Description { get; }

        /// <summary>执行命令。</summary>
        public void Apply()
        {
            _apply();
        }

        /// <summary>回退命令。</summary>
        public void Revert()
        {
            _revert();
        }
    }

    /// <summary>批量命令。一次撤销回滚整批变更。</summary>
    public sealed class CompositeCommand : IPropertyCommand
    {
        private readonly IReadOnlyList<IPropertyCommand> _commands;

        /// <summary>创建批量命令。</summary>
        /// <param name="description">命令描述。</param>
        /// <param name="commands">子命令，按执行顺序排列。</param>
        public CompositeCommand(string description, IReadOnlyList<IPropertyCommand> commands)
        {
            Description = description ?? throw new ArgumentNullException(nameof(description));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        /// <summary>命令描述。</summary>
        public string Description { get; }

        /// <summary>子命令数量。</summary>
        public int Count => _commands.Count;

        /// <summary>执行命令。</summary>
        public void Apply()
        {
            for (int i = 0; i < _commands.Count; i++)
            {
                _commands[i].Apply();
            }
        }

        /// <summary>回退命令。逆序回退，后写的先撤。</summary>
        public void Revert()
        {
            for (int i = _commands.Count - 1; i >= 0; i--)
            {
                _commands[i].Revert();
            }
        }
    }
}
