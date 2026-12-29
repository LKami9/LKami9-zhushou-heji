using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;

using OmniToolbox.Common.Module.Abstractions;
using OmniToolbox.Common.Module.Enums;
using OmniToolbox.Common.Module.Models;
using OmniToolbox.Host;
using OmniToolbox.Notifications;
using OmniToolbox.UI;
using OmniToolbox.UI.Controls;
using OmniToolbox.UI.Theme;
using TreeTools.Lifecycle;

namespace LKami9.Interface;

/// <summary>
/// LKami9放大镜 · 轻量版
/// 鼠标移过即显示跟随的方形放大镜片；只保留倍率与镜片尺寸两项设置。
///
/// 捕获源使用 Dalamud 视口贴图，通过 ImGui 绘制回调在「所有插件窗口已绘制、
/// 镜片尚未绘制」的瞬间调用 Dalamud 自己的 Update() 由 GPU 复制后台缓冲：
/// 能放大游戏画面与其他插件文字，不递归截到镜片自身，且镜片位于游戏窗口内最顶层、
/// 不拦截任何游戏输入。捕获回调与镜片绘制按 ImGui 命令顺序排在同一帧内（先捕获、后绘制），
/// 每帧连续显示镜片、不隔帧，也完全不碰 COM 虚表。
/// 关闭时立即释放贴图，常驻零显存、零每帧拷贝。
///
/// 短命令：/mg 开关，/mg 3 设为 3 倍。
/// </summary>
[ModuleApiVersion(1)]
public sealed class LKami9Magnifier : OmniModuleBase
{
    private const string ShortCommand = "/mg";

    private const int MinZoomPercent = 150;
    private const int MaxZoomPercent = 800;
    private const int MinLensSize    = 120;
    private const int MaxLensSize    = 900;

    private sealed class Settings
    {
        public int  ConfigVersion { get; set; } = 2;
        public bool Active        { get; set; } = false;
        public int  ZoomPercent   { get; set; } = 300;   // 1.5x ~ 8x
        public int  LensSize      { get; set; } = 320;   // 镜片边长（逻辑像素）
    }

    private Settings config = new();

    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Interface,
        Author   = "LKami9",
        Commands =
        [
            new("CmdShort", ShortCommand),
        ],
    };

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(
        new Dictionary<string, string>
        {
            ["Title"]       = "LKami9放大镜",
            ["Description"] = "轻量游戏内置放大镜：鼠标移过去即可在窗口最顶层方形放大局部区域，游戏与其他插件文字都能放大，不拦截操作；倍率与镜片大小可调。/mg 开关。",

            ["CmdShort"]   = "放大镜开关与倍率（/mg 开关，/mg 3 设 3 倍）",
            ["ShortHelp"]  = "LKami9 放大镜：/mg 开关，/mg 3 设 3 倍",

            ["StatusOff"]       = "已关闭，开启后仅在放大时占用资源。",
            ["StatusOn"]        = "跟随放大中 · {0:0.0}× · 镜片 {1}px",
            ["StatusCapture"]   = "正在准备画面捕获…",
            ["StatusCaptureErr"]= "画面捕获失败：{0}",

            ["QuickToggle"]  = "开启放大镜",
            ["QuickTurnOff"] = "关闭放大镜",
            ["ZoomLabel"]    = "放大倍率",
            ["ZoomFormat"]   = "%.1f×",
            ["SizeLabel"]    = "镜片尺寸",
            ["SizeFormat"]   = "%d px",
            ["HelpTitle"]    = "用法",
            ["HelpBody"]     = "开启后方形镜片在窗口最顶层跟随鼠标实时放大，游戏画面和其他插件文字都能看清，不挡住点击；/mg 开关，/mg 3 直接设为 3 倍。关闭时立即释放捕获，无后台开销。",

            ["NotifyOn"]      = "放大镜已开启",
            ["NotifyOff"]     = "放大镜已关闭",
            ["NotifyZoom"]    = "放大倍率：{0:0.0}×",
            ["NotifyUnknown"] = "用法：/mg 开关，/mg 3 设 3 倍",
        });

    public override bool HasSettings => true;

    // ---------- 运行态 ----------
    private static readonly ImDrawCallback CaptureDelegate = MakeCaptureDelegate();
    private static LKami9Magnifier? activeInstance;

    private static unsafe ImDrawCallback MakeCaptureDelegate() => CaptureCallback;

    private IDalamudTextureWrap? capture;
    private Action?              captureUpdate;
    private bool                 capturePending;
    private CancellationTokenSource? captureCts;
    private ICommandManager?     shortCommandManager;
    private bool                 shortCommandRegistered;
    private string?              captureError;

    #region 生命周期

    protected override void OnStart(FeatureLifetime activation)
    {
        activeInstance = this;
        var uiBuilder = DalamudServices.PluginInterface.UiBuilder;
        activation.OnStopping(() =>
        {
            uiBuilder.Draw -= this.OnDraw;
            if (ReferenceEquals(activeInstance, this))
                activeInstance = null;
        });
        uiBuilder.Draw += this.OnDraw;

        this.captureCts = new CancellationTokenSource();
        activation.OnStopping(() =>
        {
            this.captureCts?.Cancel();
            this.captureCts?.Dispose();
            this.captureCts = null;
            this.ReleaseCapture();
        });

        this.RegisterShortCommand(activation);
        this.captureError = null;
        if (this.config.Active)
            this.RequestCapture();
    }

    protected override void OnStop() => this.captureError = null;

    protected override void OnDestroy() => this.ReleaseCapture();

    private void RegisterShortCommand(FeatureLifetime activation)
    {
        if (this.shortCommandRegistered)
            return;

        try
        {
            this.shortCommandManager =
                DalamudServices.PluginInterface.GetService(typeof(ICommandManager)) as ICommandManager;
            if (this.shortCommandManager == null)
            {
                DalamudServices.PluginLog.Information("[LKami9放大镜] 找不到命令服务，/mg 未注册");
                return;
            }

            this.shortCommandRegistered = this.shortCommandManager.AddHandler(
                ShortCommand,
                new CommandInfo(this.OnShortCommand) { HelpMessage = OmniLoc.Get(this, "ShortHelp") });

            if (this.shortCommandRegistered)
                activation.OnStopping(this.UnregisterShortCommand);
        }
        catch (Exception ex)
        {
            this.shortCommandRegistered = false;
            DalamudServices.PluginLog.Warning(ex, "[LKami9放大镜] 注册 /mg 失败");
        }
    }

    private void UnregisterShortCommand()
    {
        if (!this.shortCommandRegistered)
            return;

        try
        {
            if (this.shortCommandManager != null && this.shortCommandManager.Commands.ContainsKey(ShortCommand))
                this.shortCommandManager.RemoveHandler(ShortCommand);
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9放大镜] 注销 /mg 失败");
        }

        this.shortCommandRegistered = false;
        this.shortCommandManager    = null;
    }

    #endregion

    #region 命令

    private void OnShortCommand(string command, string arguments) => this.HandleCommand(arguments);

    public override bool TryHandleCommand(string arguments)
    {
        this.HandleCommand(arguments);
        return true;
    }

    private void HandleCommand(string raw)
    {
        var arg = raw.Trim();

        if (arg.Length == 0)
        {
            this.SetActive(!this.config.Active);
        }
        else if (TryParseZoom(arg, out var percent))
        {
            this.config.ZoomPercent = percent;
            this.Notify("NotifyZoom", this.Zoom);
        }
        else if (arg.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            this.SetActive(true);
        }
        else if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            this.SetActive(false);
        }
        else
        {
            this.Notify("NotifyUnknown");
        }
    }

    private static bool TryParseZoom(string text, out int percent)
    {
        if (double.TryParse(text, out var value))
        {
            percent = Math.Clamp(value <= 20 ? (int)Math.Round(value * 100) : (int)Math.Round(value),
                                 MinZoomPercent, MaxZoomPercent);
            return true;
        }
        percent = 0;
        return false;
    }

    private void SetActive(bool active)
    {
        this.config.Active = active;
        this.captureError  = null;
        if (active)
            this.RequestCapture();
        else
            this.ReleaseCapture();   // 关闭即释放：不留常驻显存与每帧整屏拷贝
        this.Notify(active ? "NotifyOn" : "NotifyOff");
    }

    private void Notify(string key, params object[] args)
    {
        try
        {
            var template = OmniLoc.Get(this, key);
            OmniNotifier.Chat(args.Length == 0 ? template : string.Format(template, args));
        }
        catch
        {
            // 通知失败不影响主功能
        }
    }

    private float Zoom => this.config.ZoomPercent / 100f;

    #endregion

    #region 画面捕获

    /// <summary>
    /// 懒加载一张整屏视口贴图（关闭自动更新，改由 ImGui 绘制回调手动刷新）。
    /// 回调落在所有插件窗口绘制完毕、镜片尚未绘制的瞬间，因此能捕获插件文字且不会套娃；
    /// 开启 KeepTransparency 让 Update() 只做 GPU 拷贝、不解绑宿主渲染目标，
    /// 使同帧后续的镜片绘制正常生效。放大时只改 UV，不读回 CPU，不拦截输入。
    /// </summary>
    private void RequestCapture()
    {
        if (this.capture is not null || this.capturePending)
            return;

        var cts = this.captureCts;
        if (cts is null || cts.IsCancellationRequested)
            return;

        this.capturePending = true;
        try
        {
            var args = new ImGuiViewportTextureArgs
            {
                ViewportId            = ImGui.GetMainViewport().ID,
                AutoUpdate            = false,
                TakeBeforeImGuiRender = false,
                // 必须为 true：false 时 Update() 内部 StripAlpha 会 OMSetRenderTargets(null)
                // 解绑当前渲染目标且不恢复，导致同一帧后续的镜片绘制全部落空。
                KeepTransparency      = true,
                Uv0                   = Vector2.Zero,
                Uv1                   = Vector2.One,
            };

            var task = DalamudServices.TextureProvider.CreateFromImGuiViewportAsync(
                args, "LKami9Magnifier.viewport", cts.Token);

            _ = task.ContinueWith(t =>
            {
                this.capturePending = false;
                if (t.IsFaulted)
                {
                    var message = t.Exception?.GetBaseException().Message ?? "unknown";
                    DalamudServices.PluginLog.Warning(t.Exception, "[LKami9放大镜] 视口捕获贴图创建失败");
                    if (cts.IsCancellationRequested || !this.config.Active)
                        return;
                    this.captureError = message;
                    return;
                }

                if (t.IsCanceled)
                    return;

                var wrap = t.Result;
                if (cts.IsCancellationRequested || !this.config.Active)
                {
                    wrap.Dispose();
                    return;
                }

                try
                {
                    var update = wrap.GetType().GetMethod("Update", BindingFlags.Instance | BindingFlags.Public);
                    if (update is null)
                        throw new MissingMethodException("ViewportTextureWrap.Update");
                    this.captureUpdate = update.CreateDelegate<Action>(wrap);
                    this.capture       = wrap;
                    this.captureError  = null;
                }
                catch (Exception ex)
                {
                    DalamudServices.PluginLog.Warning(ex, "[LKami9放大镜] 绑定视口刷新失败");
                    wrap.Dispose();
                    this.captureError = ex.Message;
                }
            }, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            this.capturePending = false;
            DalamudServices.PluginLog.Warning(ex, "[LKami9放大镜] 视口捕获贴图创建异常");
            this.captureError = ex.Message;
        }
    }

    private void ReleaseCapture()
    {
        this.capturePending = false;
        var wrap = this.capture;
        this.capture       = null;
        this.captureUpdate = null;
        wrap?.Dispose();
    }

    /// <summary>
    /// ImGui 渲染命令回调：与镜片绘制同帧入队，且入队顺序在镜片之前。
    /// 执行时本帧全部插件窗口已绘制、镜片命令尚未执行，因此捕获到纯净的
    /// 「游戏 + 插件文字」，不会套娃，也无需隔帧跳过镜片。
    /// 仅调用 Dalamud 自己的 ViewportTextureWrap.Update()，不直接操作 COM / D3D11 状态；
    /// 即使内部实现变化也只会抛出可被 catch 的托管异常，不会带崩游戏。
    /// </summary>
    private static unsafe void CaptureCallback(ImDrawList* parentList, ImDrawCmd* cmd)
    {
        try
        {
            activeInstance?.captureUpdate?.Invoke();
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9放大镜] 画面刷新失败");
        }
    }

    #endregion

    #region 每帧绘制

    private unsafe void OnDraw()
    {
        // 关闭时立即返回：无状态写入、无贴图更新、无分配
        if (!this.IsEnabled || this.Activation.IsStopping || !this.config.Active)
            return;

        if (this.capture is null)
        {
            this.RequestCapture();
            return;
        }

        if (!ImGui.IsMousePosValid())
            return;

        var viewport = ImGui.GetMainViewport();
        var mouse    = ImGui.GetIO().MousePos;
        if (mouse.X < viewport.Pos.X || mouse.Y < viewport.Pos.Y ||
            mouse.X > viewport.Pos.X + viewport.Size.X ||
            mouse.Y > viewport.Pos.Y + viewport.Size.Y)
            return;

        var size     = OmniTheme.Scale(this.config.LensSize);
        var half     = new Vector2(size * 0.5f);
        var rel      = mouse - viewport.Pos;
        var centerUv = new Vector2(rel.X / viewport.Size.X, rel.Y / viewport.Size.Y);
        var zoom     = this.Zoom;
        // 源区域始终维持固定宽高比：只把采样中心约束在合法范围，
        // 避免分别对 uvMin/uvMax 做 clamp 时边缘像素被拉伸产生畸变。
        var halfUv   = new Vector2(
            Math.Min(half.X / zoom / viewport.Size.X, 0.5f),
            Math.Min(half.Y / zoom / viewport.Size.Y, 0.5f));
        var clamped  = new Vector2(
            Math.Clamp(centerUv.X, halfUv.X, 1f - halfUv.X),
            Math.Clamp(centerUv.Y, halfUv.Y, 1f - halfUv.Y));
        var uvMin    = clamped - halfUv;
        var uvMax    = clamped + halfUv;

        var draw = ImGui.GetForegroundDrawList(viewport);

        // 先入队捕获：ImGui 按入队顺序执行绘制命令，此时本帧插件文字已画好、镜片尚未画，
        // 因此不会把镜片自身截进去，也不需要隔帧隐藏镜片（隔帧会造成明显频闪）。
        draw.AddCallback(CaptureDelegate, null);

        var accent = OmniTheme.Color(OmniTheme.ControlAccent, 1f);
        var min    = mouse - half;
        var max    = mouse + half;
        var pad    = new Vector2(OmniTheme.Scale(3f));

        draw.AddRectFilled(min - pad, max + pad, OmniTheme.Color(new Vector4(0f, 0f, 0f, 0.45f), 1f));
        draw.AddImage(this.capture.Handle, min, max, uvMin, uvMax);
        draw.AddRect(min, max, accent, 0f, ImDrawFlags.None, MathF.Max(1f, OmniTheme.Scale(2f)));
    }

    private string StatusText
    {
        get
        {
            if (this.captureError is not null)
                return string.Format(OmniLoc.Get(this, "StatusCaptureErr"), this.captureError);
            return this.config.Active
                ? string.Format(OmniLoc.Get(this, "StatusOn"), this.Zoom, this.config.LensSize)
                : OmniLoc.Get(this, "StatusOff");
        }
    }

    #endregion

    #region 设置页

    public override bool ResetSettings()
    {
        var before = Snapshot();

        this.config.Active      = false;
        this.config.ZoomPercent = 300;
        this.config.LensSize    = 320;
        this.ReleaseCapture();

        return before != Snapshot();

        (bool, int, int) Snapshot() => (this.config.Active, this.config.ZoomPercent, this.config.LensSize);
    }

    public override bool DrawSettings()
    {
        var changed = false;

        ImGui.TextWrapped(this.StatusText);
        ImGui.Spacing();

        if (OmniControls.SmallButton(OmniLoc.Get(this, this.config.Active ? "QuickTurnOff" : "QuickToggle"), this.config.Active))
        {
            this.SetActive(!this.config.Active);
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var controlWidth = OmniTheme.Scale(300f);
        var zoom = this.Zoom;
        if (OmniControls.SliderFloat(OmniLoc.Get(this, "ZoomLabel") + "##L9MGZoom", ref zoom,
                MinZoomPercent / 100f, MaxZoomPercent / 100f, OmniLoc.Get(this, "ZoomFormat"), controlWidth))
        {
            this.config.ZoomPercent = (int)Math.Round(zoom * 100f);
            changed = true;
        }

        var size = this.config.LensSize;
        if (OmniControls.SliderInt(OmniLoc.Get(this, "SizeLabel") + "##L9MGSize", ref size,
                MinLensSize, MaxLensSize, OmniLoc.Get(this, "SizeFormat"), controlWidth))
        {
            this.config.LensSize = size;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextUnformatted(OmniLoc.Get(this, "HelpTitle"));
        ImGui.TextWrapped(OmniLoc.Get(this, "HelpBody"));

        return changed;
    }

    #endregion
}
