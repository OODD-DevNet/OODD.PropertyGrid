// 编辑器类型特性。给属性点名"这一格用哪种编辑器"。
//
// 为什么不直接用 System.ComponentModel.EditorAttribute：
//   · .NET Framework 上它的单参构造函数 (Type) 是公开的，.NET Core 上不是
//     （实测 net8.0 的公开面只有 ()、(string,string)、(string,Type)、(Type,Type)），
//     同一份声明在四个目标框架上编译结果不一样，样例与用户代码都得按框架改写法；
//   · 它的 EditorType 是受保护成员，取值只能靠反射按名字读。
//
// 自带一份就干净了：一个公开的 Type 属性，四个目标框架上写法与行为完全一致。
// 名字取 EditorType 而不是 Editor，是为了不和 System.ComponentModel.EditorAttribute
// 撞名——两个都导入的调用方写 [Editor(...)] 会变成二义性错误。

using System;

namespace OODD.PropertyModel
{
    /// <summary>给属性指定编辑器类型。注册表按这个类型找工厂。</summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class EditorTypeAttribute : Attribute
    {
        /// <summary>构造特性。</summary>
        /// <param name="editorType">编辑器类型。注册表里要能按它找到工厂。</param>
        public EditorTypeAttribute(Type editorType)
        {
            EditorType = editorType ?? throw new ArgumentNullException(nameof(editorType));
        }

        /// <summary>编辑器类型。</summary>
        public Type EditorType { get; }
    }
}
