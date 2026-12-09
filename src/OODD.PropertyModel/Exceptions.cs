using System;

namespace OODD.PropertyModel
{
    /// <summary>属性模型层的异常基类。</summary>
    public class PropertyModelException : Exception
    {
        /// <summary>创建异常。</summary>
        public PropertyModelException()
        {
        }

        /// <summary>创建异常。</summary>
        /// <param name="message">异常信息。</param>
        public PropertyModelException(string message)
            : base(message)
        {
        }

        /// <summary>创建异常。</summary>
        /// <param name="message">异常信息。</param>
        /// <param name="innerException">内部异常。</param>
        public PropertyModelException(string message, Exception? innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>按路径读写对象时失败。</summary>
    public sealed class PropertyAccessException : PropertyModelException
    {
        /// <summary>创建异常。</summary>
        /// <param name="path">出错的路径。</param>
        /// <param name="message">异常信息。</param>
        public PropertyAccessException(PropertyPath path, string message)
            : base(message)
        {
            Path = path;
        }

        /// <summary>创建异常。</summary>
        /// <param name="path">出错的路径。</param>
        /// <param name="message">异常信息。</param>
        /// <param name="innerException">内部异常，通常是属性 setter 抛出的原始异常。</param>
        public PropertyAccessException(PropertyPath path, string message, Exception? innerException)
            : base(message, innerException)
        {
            Path = path;
        }

        /// <summary>出错的路径。</summary>
        public PropertyPath Path { get; }
    }

    /// <summary>结构算子无法完成请求的操作。</summary>
    public sealed class StructureOperationException : PropertyModelException
    {
        /// <summary>创建异常。</summary>
        /// <param name="path">出错的集合路径。</param>
        /// <param name="message">异常信息。</param>
        public StructureOperationException(PropertyPath path, string message)
            : base(message)
        {
            Path = path;
        }

        /// <summary>创建异常。</summary>
        /// <param name="path">出错的集合路径。</param>
        /// <param name="message">异常信息。</param>
        /// <param name="innerException">内部异常。</param>
        public StructureOperationException(PropertyPath path, string message, Exception? innerException)
            : base(message, innerException)
        {
            Path = path;
        }

        /// <summary>出错的集合路径。</summary>
        public PropertyPath Path { get; }
    }
}
