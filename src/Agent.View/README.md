# 简单的 WPF 依赖注入

只保留三部分：

- `App.xaml.cs`：手动注册 ViewModel、View 和 Service，创建一个容器。
- `ViewModelLocator.cs`：提供供 XAML 绑定的 ViewModel 属性。
- View 的 XAML：设置 DataContext。

当前主窗口使用：

```xml
DataContext="{Binding Main, Source={StaticResource Locator}}"
```

## 新增 ViewModel

例如以后新增 `SettingsViewModel`，只需：

1. 在 `App.OnStartup` 的容器构建之前注册：

   ```csharp
   services.AddTransient<SettingsViewModel>();
   ```

2. 在 `ViewModelLocator` 增加一个属性：

   ```csharp
   public SettingsViewModel Settings => Get<SettingsViewModel>();
   ```

3. 在对应 View 中绑定：

   ```xml
   DataContext="{Binding Settings, Source={StaticResource Locator}}"
   ```

## 新增 Service

在 App 的同一注册位置明确登记接口和实现，例如：

```csharp
services.AddSingleton<IChatService, ChatService>();
```

这是未来服务的注册示例；接口和实现需自己新增。ViewModel 在构造函数中接收 `IChatService`，容器会自动注入。Singleton 表示共享实例，Transient 表示每次解析创建实例，按需要选择。

View 只有在通过容器创建时才需要注册；直接由 XAML 创建的控件无需登记。业务 ViewModel 不必直接访问 `App.Services`。

这是可复制的简单写法，不是自动注册框架：没有类型扫描、名称索引、专用 VM 基类、导航或自动 Scope。保留了退出时释放容器和 Locator 的设计器判断。

在 Visual Studio 中将 `Agent.View` 设为启动项目，按 F5。当前仍使用 .NET Framework 4.8 和原有 NuGet 包。
