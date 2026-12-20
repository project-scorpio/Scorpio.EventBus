# Scorpio.EventBus

[![CI](https://github.com/project-scorpio/Scorpio.EventBus/actions/workflows/ci.yml/badge.svg)](https://github.com/project-scorpio/Scorpio.EventBus/actions/workflows/ci.yml)

[Scorpio.Core](https://github.com/project-scorpio/Scorpio.Core) 的轻量进程内事件总线：事件就是普通 .NET 对象，发布者通过 `IEventBus` 与消费者解耦。每次发布按顺序等待匹配的处理器；异常和取消语义对调用方透明。

当前是独立的新仓库和**预览版 `0.1.5-preview.1`**（尚未发布到公共 NuGet 源，发布前仍需维护者完成发布评审）。它有意不兼容旧单体仓库 `scorpio` 中的 `Scorpio.EventBus` 0.1.3：不保留旧 `sender` 参数、工厂、错误处理器、重试或远程消息基础设施。旧调用方迁移见[从旧版迁移](#从旧版迁移)。

## 包与依赖

| 包 | 目标框架 | 作用 |
| --- | --- | --- |
| `Scorpio.EventBus` | `netstandard2.0;net10.0` | `IEventBus`、`IEventHandler<TEvent>`、`EventBusModule` 与依赖注入扩展；依赖新 Core 包 `Scorpio` `0.1.5` |

完整工作区包含同级 `Scorpio.Core` 源码时，构建默认走项目引用；独立 checkout / CI 走 NuGet 包引用。当前 `Scorpio` `0.1.5` 尚未在公共 nuget.org 发布，所以本仓库的 CI 会检出公开的 `Scorpio.Core` `v0.1.5` 源码作为同级项目构建。详见[构建、版本与发布](docs/build-and-release.md)。

## 快速开始

### 1. 定义事件和处理器

事件不需要基类、消息名或序列化：

```csharp
public sealed class OrderPaidEvent
{
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
    public string Source { get; set; }
}

public sealed class SendOrderPaidEmail : IEventHandler<OrderPaidEvent>
{
    private readonly IEmailSender _emailSender;

    public SendOrderPaidEmail(IEmailSender emailSender) => _emailSender = emailSender;

    public Task HandleAsync(OrderPaidEvent eventData, CancellationToken cancellationToken = default)
        => _emailSender.SendPaidAsync(eventData.OrderId, cancellationToken);
}
```

`IEmailSender` 是应用自己的服务示例，需要由宿主注册。

### 2. 注册总线和处理器

在普通 `IServiceCollection` 宿主中显式注册：

```csharp
using Microsoft.Extensions.DependencyInjection;
using Scorpio.EventBus;

services.AddScorpioEventBus();
services.AddEventHandler<OrderPaidEvent, SendOrderPaidEmail>(); // 默认 Transient
// 可选：services.AddEventHandler<OrderPaidEvent, SendOrderPaidEmail>(ServiceLifetime.Scoped);
```

使用 Scorpio 模块宿主时，依赖 `EventBusModule` 即可自动获得单例 `IEventBus`，模块内只需显式注册处理器：

```csharp
using Microsoft.Extensions.DependencyInjection;
using Scorpio.EventBus;
using Scorpio.Modularity;

[DependsOn(typeof(EventBusModule))]
public sealed class AppModule : ScorpioModule
{
    public override void ConfigureServices(ConfigureServicesContext context)
    {
        context.Services.AddEventHandler<OrderPaidEvent, SendOrderPaidEmail>();
    }
}
```

`AddScorpioEventBus()` 幂等并保留已有的自定义总线的注册；`EventBusModule` 与它同时调用也不会产生多个总线。`AddEventHandler<TEvent, THandler>()` **不会自动去重**，重复调用代表同一事件上重复订阅。

### 3. 发布事件

```csharp
public sealed class OrderService
{
    private readonly IEventBus _eventBus;

    public OrderService(IEventBus eventBus) => _eventBus = eventBus;

    public Task MarkPaidAsync(Guid orderId, decimal amount, CancellationToken cancellationToken)
        => _eventBus.PublishAsync(
            new OrderPaidEvent { OrderId = orderId, Amount = amount, Source = nameof(OrderService) },
            cancellationToken);
}
```

`await PublishAsync(...)` 完成时，本次快照中的处理器已按顺序完成；没有订阅者时立即成功返回。

### 4. 运行期临时订阅

真实业务优先使用 DI 注册；委托或现有实例适合适配器、测试或需要临时监听的场景：

```csharp
IDisposable subscription = eventBus.Subscribe<OrderPaidEvent>(async (eventData, ct) =>
{
    await NotifyAsync(eventData, ct);
});

// 只退订，不释放传入的 handler 或委托捕获的对象；可重复调用。
subscription.Dispose();
```

`Subscribe<TEvent>(IEventHandler<TEvent>)` 同样只注册调用方拥有的实例，总线不负责释放它。不要用 `services.AddTransient<IEventHandler<TEvent>, MyHandler>()` 期望总线自动发现；它走标准 DI 解析，与总线的注册清单是两回事。

## 生命周期：谁创建、谁释放

| 注册 / 订阅方式 | 谁创建实例 | 每次发布的行为 | 谁释放 |
| --- | --- | --- | --- |
| `AddEventHandler<TEvent, THandler>()`（默认 `Transient`） | DI 的独立 scope | 每个处理器每次被调用都新建 scope 和实例 | 调用结束后立即释放 scope；`IDisposable` 的 Transient 被释放 |
| `AddEventHandler<..., ...>(ServiceLifetime.Scoped)` | DI 的独立 scope | 每次处理器调用新建 scope，得到该 scope 内的实例 | 同上；不与发布者请求的 scope 共享，也不在同一次发布的两个处理器之间共享 |
| `AddEventHandler<..., ...>(ServiceLifetime.Singleton)` | 根容器 | 所有发布复用同一实例 | 宿主释放根容器时处理；可能被并发调用，必须线程安全且不能依赖 scoped 服务 |
| `IEventBus.Subscribe<TEvent>(IEventHandler<TEvent>)` | 调用方 | 直接调用同一实例 | 调用方；退订不释放实例，并发发布可能同时进入它 |
| `IEventBus.Subscribe<TEvent>(Func<TEvent, CancellationToken, Task>)` | 调用方 / 闭包 | 直接调用同一委托 | 调用方；确保委托返回的异步异常通过 Task 传播（使用正确的 `async` lambda） |

总线和所有订阅操作（`AddScorpioEventBus`、`AddEventHandler`、`Subscribe`、`Dispose`、`PublishAsync`）均支持多线程并发使用；发布期间不持有全局锁。多个发布者同时调用同一个 Singleton 或手动处理器时，处理器自身必须线程安全。

## 执行语义

### 顺序与快照

- 对同一个 `IEventBus` 实例，一次发布的处理顺序是：**DI 注册顺序**（按 `AddEventHandler` 调用顺序，全部先于手动订阅）→ **manual 订阅顺序**（按 `Subscribe` 调用顺序）；同一事件类型精确匹配。
- 只匹配发布时的静态类型 `TEvent`，不递归匹配基类或接口，不做运行时 `Type` 分发。`OrderEvent e = new OrderPaidEvent(); PublishAsync(e)` 只触发 `IEventHandler<OrderEvent>`。
- 每次发布开始时取得快照；之后新增的订阅只影响后续发布。快照后调用 `Dispose` 也不会取消本次已在途的调用（已进入快照的 handler 仍可能被调用）；退订成功不等于在途调用已结束。总线不提供 `DrainAsync`。
- 同一个处理器内再次 `PublishAsync` 会内联执行内层事件，完成后再回到外层；**不提供自动环路检测或跨事件原子性**，调用方须避免无限重入。
- 不同事件类型、不同并发发布之间不承诺全局顺序；多个处理器按顺序 `await`，不并行、不 `Task.Run`、不 fire-and-forget。

### 异常：fail-fast，不重试

第一个抛出的异常（同步抛错、异步 Task fault、自定义异常）会按原类型、消息和堆栈传播给发布者；后续处理器不再调用。前面已经执行的处理器的副作用不会自动回滚。总线不吞异常、不包装、不聚合、不自动重试或写错误事件；需要重试或补偿由调用方 / 宿主决定。处理器返回 `null` Task 会被视为实现缺陷并抛出 `InvalidOperationException`（仍会释放 DI scope）。

### 取消：协作式

若发布前令牌已取消，则在创建 scope 或解析任何 handler 之前结束，不调用任何处理器。每个处理器开始前再次检查令牌；令牌传给处理器，处理器若忽略取消并继续等待，总线只能等它返回后才结束，并表现为取消。处理器返回后若令牌已取消，不再启动下一个处理器。总线没有内部超时、后台遗弃或强制中止。

### 不做的事

这是进程内、尽力而为的通知总线：**不提供持久化（Outbox/Inbox）、至少一次或恰好一次投递、死信、重试/退避、熔断、后台队列、批处理、背压、限流、跨进程 RabbitMQ 传输或分布式事务**。进程崩溃或发布者不重试时，事件可能没有送达；发布事件也不会与数据库写入自动原子提交。处理器的业务幂等由应用负责。需要可靠跨服务送达时，应另行设计传输层或 Outbox，而不是把本库当消息队列。

## 从旧版迁移

旧 `scorpio` 0.1.3 的写法：

```csharp
public class SendOrderPaidEmail : IEventHandler<OrderPaidEvent>
{
    public Task HandleEventAsync(object sender, OrderPaidEvent eventData)
        => _mailer.SendPaidAsync(eventData.OrderId, CancellationToken.None);
}

var subscription = eventBus.Subscribe<OrderPaidEvent>(new SendOrderPaidEmail());
await eventBus.PublishAsync(this, new OrderPaidEvent { OrderId = id });
```

新写法（推荐启动时显式注册）：

```csharp
public sealed class SendOrderPaidEmail : IEventHandler<OrderPaidEvent>
{
    public Task HandleAsync(OrderPaidEvent eventData, CancellationToken cancellationToken = default)
        => _mailer.SendPaidAsync(eventData.OrderId, cancellationToken);
}

services.AddScorpioEventBus();
services.AddEventHandler<OrderPaidEvent, SendOrderPaidEmail>();

await eventBus.PublishAsync(new OrderPaidEvent { OrderId = id }, cancellationToken);
```

主要不兼容变化：

- `HandleEventAsync(object sender, TEvent)` → `HandleAsync(TEvent, CancellationToken)`；`PublishAsync(sender, data)` → `PublishAsync(data, cancellationToken)`。旧 `sender` 的业务含义由事件自己的字段（如 `Source`）表达或直接删除。
- 手动委托 `Subscribe(Func<object, TEvent, Task>)` → `Subscribe(Func<TEvent, CancellationToken, Task>)`；退订统一使用 `IDisposable.Dispose()`，不再有 `Unsubscribe...` / `UnsubscribeAll`。
- `Subscribe<TEvent, THandler>()` / 工厂 / 反射注册 → `AddEventHandler<TEvent, THandler>(ServiceLifetime)`；只支持显式注册。`LocalEventBus` 不再公开。
- 删除 `EnabledErrorHandle`、`UseRetryStrategy`、`IEventErrorHandler`、错误上下文、事件名/信封、非泛型 `IEventHandler`、`PublishAsync(Type, ...)` 和旧工厂类型。旧行为中“发布派生事件同时触发基类/接口处理器”和“一个事件被多态递归命中”也不保留。

构建与发布见[构建、版本与发布](docs/build-and-release.md)，验证证据见[验证记录](docs/verification.md)。

## 仓库结构

```text
src/Scorpio.EventBus/           库源码（netstandard2.0 + net10.0）
test/Scorpio.EventBus.Tests/    xUnit 测试（net10.0）
build/ + build.*               Cake 构建入口与脚本
.github/workflows/ci.yml       GitHub Actions 流水线
docs/                          构建、发布与验证记录
```

## 许可

[MIT](LICENSE) © Pluto Studio
