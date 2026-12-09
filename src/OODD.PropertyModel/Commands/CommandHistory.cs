using System;
using System.Collections.Generic;

namespace OODD.PropertyModel
{
    /// <summary>
    /// 撤销/重做栈。所有写回都以命令形式入栈，所以撤销是免费的。
    /// </summary>
    public sealed class CommandHistory
    {
        private readonly List<IPropertyCommand> _undo = new List<IPropertyCommand>();
        private readonly List<IPropertyCommand> _redo = new List<IPropertyCommand>();

        /// <summary>可撤销的命令数量。</summary>
        public int UndoCount => _undo.Count;

        /// <summary>可重做的命令数量。</summary>
        public int RedoCount => _redo.Count;

        /// <summary>是否可撤销。</summary>
        public bool CanUndo => _undo.Count > 0;

        /// <summary>是否可重做。</summary>
        public bool CanRedo => _redo.Count > 0;

        /// <summary>栈顶的待撤销命令。</summary>
        public IPropertyCommand? PeekUndo => _undo.Count == 0 ? null : _undo[_undo.Count - 1];

        /// <summary>栈顶的待重做命令。</summary>
        public IPropertyCommand? PeekRedo => _redo.Count == 0 ? null : _redo[_redo.Count - 1];

        /// <summary>入栈一条命令。新命令会清空重做栈。</summary>
        /// <param name="command">命令。</param>
        public void Push(IPropertyCommand command)
        {
            if (command == null)
            {
                throw new ArgumentNullException(nameof(command));
            }

            _undo.Add(command);
            _redo.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>撤销栈顶命令。</summary>
        /// <returns>有可撤销命令时返回 true。</returns>
        public bool Undo()
        {
            if (_undo.Count == 0)
            {
                return false;
            }

            IPropertyCommand command = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            try
            {
                command.Revert();
            }
            catch
            {
                // 回退失败时命令不能丢，否则栈与实际状态就对不上了。
                _undo.Add(command);
                throw;
            }

            _redo.Add(command);
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>重做栈顶命令。</summary>
        /// <returns>有可重做命令时返回 true。</returns>
        public bool Redo()
        {
            if (_redo.Count == 0)
            {
                return false;
            }

            IPropertyCommand command = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            try
            {
                command.Apply();
            }
            catch
            {
                _redo.Add(command);
                throw;
            }

            _undo.Add(command);
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>清空历史。</summary>
        public void Clear()
        {
            if (_undo.Count == 0 && _redo.Count == 0)
            {
                return;
            }

            _undo.Clear();
            _redo.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>历史变化时触发。</summary>
        public event EventHandler? Changed;
    }
}
