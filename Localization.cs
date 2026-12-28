using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

internal enum AppLanguage
{
    System = 0,
    Chinese = 1,
    English = 2,
    Japanese = 3
}

internal static class L10n
{
    const string RegistryPath = @"Software\CaretType";
    const string RegistryValue = "Language";
    static readonly Dictionary<string, string[]> Strings = new Dictionary<string, string[]> {
        { "ElevatedWarning", new[] {
            "CaretType 需要以普通权限运行。\n\nWindows 会阻止管理员权限窗口使用 Win+Space 切换输入法。\n请关闭本窗口，在资源管理器中双击 CaretType 程序。\n安装或卸载输入法时会自动请求管理员权限。",
            "CaretType must run with standard user permissions.\n\nWindows blocks input method switching with Win+Space in administrator windows.\nClose this window and double-click the CaretType executable in File Explorer.\nInstalling or removing the input method will request administrator permission automatically.",
            "CaretType は通常のユーザー権限で実行してください。\n\nWindows では、管理者権限のウィンドウで Win+Space による入力方式の切り替えがブロックされます。\nこのウィンドウを閉じ、エクスプローラーで CaretType の実行ファイルをダブルクリックしてください。\n入力方式のインストールまたは削除時に、管理者権限が自動的に要求されます。" } },
        { "AnotherInstance", new[] {
            "请关闭其他 CaretType 实例后重试。\n",
            "Close other CaretType instances and try again.\n",
            "他の CaretType のインスタンスを閉じてから、もう一度お試しください。\n" } },
        { "TestTitle", new[] { "CaretType - 粘贴测试", "CaretType - native paste test", "CaretType - 貼り付けテスト" } },
        { "TestFooter", new[] {
            "输入文字、使用输入法，或尝试粘贴。",
            "Type, use an IME, or try to paste.",
            "文字を入力するか、IME を使用するか、貼り付けをお試しください。" } },
        { "TestPasteBlocked", new[] { "已拦截粘贴。", "Paste blocked.", "貼り付けをブロックしました。" } },
        { "Cut", new[] { "剪切", "Cut", "切り取り" } },
        { "Copy", new[] { "复制", "Copy", "コピー" } },
        { "Paste", new[] { "粘贴", "Paste", "貼り付け" } },
        { "SelectAll", new[] { "全选", "Select all", "すべて選択" } },
        { "TextReceived", new[] {
            "已接收文本：{0} 个 UTF-16 单元。",
            "Text received: {0} UTF-16 units.",
            "受信したテキスト：{0} UTF-16 単位。" } },
        { "InputTextLabel", new[] { "待输入文本", "Text to type", "入力するテキスト" } },
        { "PickButton", new[] { "拖动定位", "Drag to target", "ドラッグで位置指定" } },
        { "StartButton", new[] { "开始", "Start", "開始" } },
        { "ResumeButton", new[] { "继续", "Resume", "再開" } },
        { "PauseButton", new[] { "暂停", "Pause", "一時停止" } },
        { "AboutButton", new[] { "关于", "About", "バージョン情報" } },
        { "InstallButton", new[] { "安装输入法", "Install input method", "入力方式をインストール" } },
        { "ManageButton", new[] { "管理输入法", "Manage input method", "入力方式を管理" } },
        { "RemoveButton", new[] { "卸载输入法", "Uninstall input method", "入力方式をアンインストール" } },
        { "CleanupButton", new[] { "清理组件文件", "Clean up component files", "コンポーネント ファイルをクリーンアップ" } },
        { "CloseButton", new[] { "关闭", "Close", "閉じる" } },
        { "IntervalLabel", new[] { "间隔", "Interval", "間隔" } },
        { "IntervalTail", new[] { "ms · 0 为快速", "ms · 0 = fast", "ms · 0 は高速" } },
        { "IntervalAccessible", new[] { "输入间隔，毫秒", "Input interval in milliseconds", "入力間隔（ミリ秒）" } },
        { "ImeReady", new[] {
            "Windows 输入法已注册",
            "Windows input method is registered",
            "Windows 入力方式は登録済み" } },
        { "ImeIncomplete", new[] {
            "Windows 输入法注册不完整",
            "Windows input method registration is incomplete",
            "Windows 入力方式の登録が不完全です" } },
        { "ImeUnregistered", new[] {
            "Windows 输入法已注销，组件待清理",
            "Windows input method is unregistered; component cleanup is pending",
            "Windows 入力方式は登録解除済みで、コンポーネントのクリーンアップ待ちです" } },
        { "ImeNotInstalled", new[] {
            "Windows 输入法未安装",
            "Windows input method is not installed",
            "Windows 入力方式はインストールされていません" } },
        { "StatusReady", new[] {
            "按住「拖动定位」，在目标输入位置松开。",
            "Hold \"Drag to target\" and release at the destination input position.",
            "「ドラッグで位置指定」を押したまま、入力先の位置で離してください。" } },
        { "StatusInstallFirst", new[] {
            "安装 CaretType 输入法后，按 Win+Space 选择它。",
            "After installing the CaretType input method, select it with Win+Space.",
            "CaretType 入力方式をインストールしたら、Win+Space で選択してください。" } },
        { "StatusReleaseToPick", new[] {
            "在目标输入位置松开鼠标。",
            "Release the mouse at the destination input position.",
            "入力先の位置でマウス ボタンを離してください。" } },
        { "StatusPickCancelled", new[] { "已取消拖动。", "Drag cancelled.", "ドラッグをキャンセルしました。" } },
        { "StatusTargetMarked", new[] {
            "已标记目标。点击「开始」定位并输入。",
            "Target marked. Click \"Start\" to locate it and start typing.",
            "入力先をマークしました。「開始」をクリックして位置を合わせ、入力を始めます。" } },
        { "StatusPickExternal", new[] {
            "请将准星拖到外部应用的输入框。",
            "Drag the crosshair to an input box in another application.",
            "十字カーソルを他のアプリケーションの入力欄までドラッグしてください。" } },
        { "StatusFillText", new[] {
            "请先填写待输入文本。",
            "Enter the text to type first.",
            "入力するテキストを先に入力してください。" } },
        { "StatusTargetClosed", new[] {
            "目标窗口已关闭。请重新拖动定位。",
            "The target window was closed. Drag to select the target again.",
            "対象ウィンドウが閉じられました。もう一度ドラッグして位置を指定してください。" } },
        { "StatusEscHotkeyFailed", new[] {
            "无法注册 Esc 暂停。请关闭占用该热键的应用后重试。",
            "Could not register Esc for pause. Close any app using that hotkey and try again.",
            "一時停止用の Esc を登録できませんでした。そのホットキーを使用しているアプリを閉じてから、もう一度お試しください。" } },
        { "StatusActivateFailed", new[] {
            "Windows 未激活目标窗口。请将目标窗口显示出来后重试。",
            "Windows did not activate the target window. Bring the target window into view and try again.",
            "Windows は対象ウィンドウをアクティブにできませんでした。対象ウィンドウを表示してから、もう一度お試しください。" } },
        { "StatusWaitingActivation", new[] {
            "正在等待目标窗口切到前台…",
            "Waiting for the target window to come to the foreground...",
            "対象ウィンドウが前面に表示されるのを待っています…" } },
        { "StatusNotActivated", new[] {
            "目标窗口未切到前台。请将它显示出来后重试。",
            "The target window did not come to the foreground. Bring it into view and try again.",
            "対象ウィンドウが前面に表示されませんでした。表示してから、もう一度お試しください。" } },
        { "StatusConfirmingFocus", new[] {
            "正在确认输入焦点…",
            "Confirming the input focus...",
            "入力フォーカスを確認しています…" } },
        { "StatusFocusFailed", new[] {
            "无法确认输入焦点。请重新选择输入位置后重试。",
            "Could not confirm the input focus. Select the input position again and retry.",
            "入力フォーカスを確認できませんでした。入力位置を選び直してから、もう一度お試しください。" } },
        { "StatusPointBlocked", new[] {
            "落点被遮挡或已移出目标窗口。请重新拖动定位。",
            "The target point is covered or has moved outside the target window. Drag to select it again.",
            "入力位置が隠れているか、対象ウィンドウの外に移動しました。もう一度ドラッグして位置を指定してください。" } },
        { "StatusCursorFailed", new[] {
            "鼠标无法移到落点。请将目标窗口显示出来后重试。",
            "The mouse could not move to the target point. Bring the target window into view and try again.",
            "マウスを入力位置まで移動できませんでした。対象ウィンドウを表示してから、もう一度お試しください。" } },
        { "StatusTargetChanged", new[] {
            "点击前目标窗口发生变化。请将它显示出来后重试。",
            "The target window changed before the click. Bring it into view and try again.",
            "クリック前に対象ウィンドウが切り替わりました。表示してから、もう一度お試しください。" } },
        { "StatusClickRejected", new[] {
            "Windows 接收了 {0}/2 个鼠标事件。如果目标以管理员身份启动，请用普通权限重新打开。",
            "Windows received {0}/2 mouse events. If the target is running as administrator, reopen it with normal permissions.",
            "Windows が受け取ったマウス イベントは {0}/2 個です。対象が管理者として実行されている場合は、通常の権限で開き直してください。" } },
        { "StatusDisconnected", new[] {
            "输入法连接已断开。请检查已输入的内容，再开始新的任务。",
            "The input method connection was lost. Check the text already entered, then start a new task.",
            "入力方式との接続が切断されました。入力済みの内容を確認してから、新しいタスクを開始してください。" } },
        { "StatusUncertain", new[] {
            "本批文字已提交，请核对目标框里的文本和光标位置。",
            "This batch was committed. Check the text and cursor position in the target box.",
            "このバッチのテキストは入力されました。対象の入力欄でテキストとカーソル位置を確認してください。" } },
        { "StatusRejected", new[] {
            "TSF 拒绝了本批文字（0x{0}）。请检查目标输入框。",
            "TSF rejected this batch (0x{0}). Check the target input box.",
            "TSF がこのバッチを拒否しました（0x{0}）。対象の入力欄を確認してください。" } },
        { "StatusComplete", new[] {
            "输入完成。已确认 {0} 个文本单元。",
            "Typing complete. {0} text units confirmed.",
            "入力が完了しました。{0} 個のテキスト単位を確認しました。" } },
        { "StatusUnconfirmed", new[] {
            "输入法未确认。请在目标窗口按 Win+Space 选择 CaretType，再点击「继续」。{0}",
            "The input method did not confirm. In the target window, choose CaretType with Win+Space, then click \"Resume\".{0}",
            "入力方式が確認できませんでした。対象ウィンドウで Win+Space を押して CaretType を選び、「再開」をクリックしてください。{0}" } },
        { "StatusAutoSwitchFailed", new[] {
            "无法自动切换输入法。请用 Win+Space 选 CaretType 后重试。{0}",
            "Could not switch input method. Choose CaretType with Win+Space and try again.{0}",
            "入力方式を自動で切り替えられませんでした。Win+Space で CaretType を選び、再試行してください。{0}" } },
        { "StatusRestoreFailed", new[] {
            "未能自动恢复输入法，请用 Win+Space 切回。",
            "Could not restore input method; switch back with Win+Space.",
            "入力方式を元に戻せませんでした。Win+Space で切り替えてください。" } },
        { "StatusTyping", new[] {
            "正在输入 · Esc 暂停{0}",
            "Typing · Esc to pause{0}",
            "入力中 · Esc で一時停止{0}" } },
        { "StatusPaused", new[] { "已暂停。", "Paused.", "一時停止しました。" } },
        { "StatusPauseRequested", new[] {
            "已请求暂停。输入停止后可关闭窗口。",
            "Pause requested. You can close the window after typing stops.",
            "一時停止を要求しました。入力が止まったらウィンドウを閉じられます。" } },
        { "StatusFocusChangedPaused", new[] {
            "目标窗口焦点改变，已暂停。",
            "Focus moved away from the target window; paused.",
            "対象ウィンドウのフォーカスが変わったため、一時停止しました。" } },
        { "TextUnitTooLong", new[] {
            "单个文本单元超过原型支持的长度。",
            "A single text unit exceeds the length supported by the prototype.",
            "1 つのテキスト単位がプロトタイプでサポートされる長さを超えています。" } },
        { "ManagerTitle", new[] {
            "CaretType 输入法管理",
            "CaretType Input Method Management",
            "CaretType 入力方式の管理" } },
        { "ManagerHeading", new[] { "Windows 输入法", "Windows input method", "Windows の入力方式" } },
        { "UninstallConfirm", new[] {
            "卸载前请先用 Win+Space 切回原输入法，并关闭曾使用 CaretType 的目标应用。继续卸载？",
            "Before uninstalling, switch back to your original input method with Win+Space and close any apps that have used CaretType. Continue uninstalling?",
            "アンインストールする前に、Win+Space で元の入力方式に切り替え、CaretType を使用したアプリを閉じてください。アンインストールを続行しますか？" } },
        { "WaitingWindows", new[] {
            "等待 Windows 确认并完成操作…",
            "Waiting for Windows to confirm and complete the operation...",
            "Windows の確認と操作の完了を待っています…" } },
        { "NoSetupProcess", new[] {
            "Windows 未启动输入法管理进程。",
            "Windows did not start the input method setup process.",
            "Windows は入力方式のセットアップ プロセスを起動しませんでした。" } },
        { "UacCancelled", new[] {
            "已取消管理员确认。",
            "Administrator confirmation was cancelled.",
            "管理者の確認がキャンセルされました。" } },
        { "ResultSuccessInstall", new[] {
            "安装完成。按 Win+Space 选择 CaretType。",
            "Installation complete. Select CaretType with Win+Space.",
            "インストールが完了しました。Win+Space で CaretType を選択してください。" } },
        { "ResultSuccessUninstall", new[] {
            "输入法已卸载。",
            "The input method was uninstalled.",
            "入力方式をアンインストールしました。" } },
        { "ResultAdminRequired", new[] {
            "需要在 Windows 的提示中允许管理员操作。",
            "Allow the administrator operation in the Windows prompt.",
            "Windows の確認で管理者操作を許可してください。" } },
        { "ResultBusy", new[] {
            "已有一个安装或卸载操作正在执行。",
            "Another installation or removal operation is already running.",
            "別のインストールまたは削除操作が実行中です。" } },
        { "ResultAlreadyRegistered", new[] {
            "CaretType 已注册。如需重装，请先卸载。",
            "CaretType is already registered. Uninstall it first to reinstall.",
            "CaretType はすでに登録されています。再インストールするには、先にアンインストールしてください。" } },
        { "ResultPackageMissing", new[] {
            "当前程序缺少输入法组件，请使用完整构建。",
            "This program is missing the input method component. Use the complete build.",
            "このプログラムには入力方式のコンポーネントがありません。完全なビルドを使用してください。" } },
        { "ResultRegisterFailed", new[] {
            "Windows 注册输入法失败。请查看当前注册状态。",
            "Windows failed to register the input method. Check the current registration state.",
            "Windows による入力方式の登録に失敗しました。現在の登録状態を確認してください。" } },
        { "ResultUnregisterFailed", new[] {
            "Windows 注销输入法失败。请切回原输入法并关闭相关应用后重试。",
            "Windows failed to unregister the input method. Switch back to the original input method, close related apps, and try again.",
            "Windows による入力方式の登録解除に失敗しました。元の入力方式に切り替えて関連するアプリを閉じてから、もう一度お試しください。" } },
        { "ResultFileInUse", new[] {
            "组件文件正在使用。关闭曾使用 CaretType 的应用后重试。",
            "The component file is in use. Close any apps that have used CaretType and try again.",
            "コンポーネント ファイルが使用中です。CaretType を使用したアプリを閉じてから、もう一度お試しください。" } },
        { "ResultCleanupPending", new[] {
            "输入法已注销。关闭相关应用后可清理剩余组件文件。",
            "The input method is unregistered. Close related apps to clean up the remaining component files.",
            "入力方式は登録解除されました。関連するアプリを閉じると、残っているコンポーネント ファイルをクリーンアップできます。" } },
        { "ResultAccessDenied", new[] {
            "Windows 拒绝了配置目录或注册表操作。",
            "Windows denied access to the configuration directory or registry.",
            "Windows が構成フォルダーまたはレジストリへのアクセスを拒否しました。" } },
        { "ResultUnknown", new[] {
            "操作未完成。Windows 进程退出码为 {0}。",
            "The operation did not complete. Windows exit code: {0}.",
            "操作は完了しませんでした。Windows のプロセス終了コード：{0}。" } },
        { "ManagerReady", new[] {
            "已注册。按 Win+Space 选择 CaretType。\n\n卸载前请切回原输入法。",
            "Registered. Select CaretType with Win+Space.\n\nSwitch back to your original input method before uninstalling.",
            "登録済みです。Win+Space で CaretType を選択してください。\n\nアンインストールする前に元の入力方式に切り替えてください。" } },
        { "ManagerIncomplete", new[] {
            "检测到不完整的 CaretType 注册。请先卸载，再重新安装。",
            "An incomplete CaretType registration was detected. Uninstall it first, then reinstall.",
            "CaretType の不完全な登録が検出されました。先にアンインストールしてから、再インストールしてください。" } },
        { "ManagerManagedFile", new[] {
            "输入法已注销，组件文件仍在。关闭曾使用 CaretType 的应用后，可以重新清理或安装。",
            "The input method is unregistered, but the component file remains. Close apps that have used CaretType, then clean up or reinstall.",
            "入力方式は登録解除されましたが、コンポーネント ファイルが残っています。CaretType を使用したアプリを閉じてから、クリーンアップまたは再インストールを行ってください。" } },
        { "ManagerNotInstalled", new[] {
            "点击「安装输入法」，允许 Windows 的管理员确认。安装后按 Win+Space 选择 CaretType。\n\nWindows 10/11 x64，支持简体中文和英语（美国）输入配置。",
            "Click \"Install input method\" and allow the Windows administrator confirmation. After installation, select CaretType with Win+Space.\n\nWindows 10/11 x64, with Simplified Chinese and English (United States) input profiles.",
            "「入力方式をインストール」をクリックし、Windows の管理者確認を許可してください。インストール後、Win+Space で CaretType を選択してください。\n\nWindows 10/11 x64、簡体字中国語と英語（米国）の入力プロファイルに対応。" } },
        { "ManagerNoPackageSuffix", new[] {
            "\n当前程序缺少安装资源，请使用完整构建。",
            "\nThis program is missing the installation resources. Use the complete build.",
            "\nこのプログラムにはインストール リソースがありません。完全なビルドを使用してください。" } },
        { "AboutTitle", new[] { "关于 CaretType", "About CaretType", "CaretType について" } },
        { "AboutVersion", new[] { "版本 {0}", "Version {0}", "バージョン {0}" } },
        { "AboutAuthor", new[] { "作者 {0}", "Author {0}", "作者 {0}" } },
        { "AboutLicense", new[] { "许可证 {0}", "License {0}", "ライセンス {0}" } },
        { "AboutPlatform", new[] { "Windows x64 · 原型", "Windows x64 · Prototype", "Windows x64 · プロトタイプ" } },
        { "LanguageLabel", new[] { "界面语言", "Interface language", "表示言語" } },
        { "LanguageSystem", new[] { "跟随系统", "Use system language", "システムに従う" } },
        { "TopMostOff", new[] { "窗口置顶", "Always on top", "常に手前に表示" } },
        { "TopMostOn", new[] { "取消置顶", "Stop always on top", "最前面表示を解除" } }
    };
    static bool initialized;
    static int current;

    internal static AppLanguage Setting { get; private set; }

    internal static void Initialize()
    {
        Setting = ReadSetting();
        current = Resolve(Setting);
        initialized = true;
    }

    internal static void SetLanguage(AppLanguage setting)
    {
        Setting = setting;
        current = Resolve(setting);
        initialized = true;
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath))
            {
                if (key != null) key.SetValue(RegistryValue, Code(setting), RegistryValueKind.String);
            }
        }
        catch (Exception) { }
    }

    internal static string T(string key)
    {
        if (!initialized) Initialize();
        string[] values;
        if (!Strings.TryGetValue(key, out values) || values.Length < 3) return key;
        return values[current];
    }

    internal static string T(string key, params object[] args)
    {
        return string.Format(CultureInfo.CurrentCulture, T(key), args);
    }

    static AppLanguage ReadSetting()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                string value = key == null ? null : key.GetValue(RegistryValue) as string;
                if (value == "zh-Hans") return AppLanguage.Chinese;
                if (value == "en") return AppLanguage.English;
                if (value == "ja") return AppLanguage.Japanese;
            }
        }
        catch (Exception) { }
        return AppLanguage.System;
    }

    static string Code(AppLanguage setting)
    {
        switch (setting)
        {
            case AppLanguage.Chinese: return "zh-Hans";
            case AppLanguage.English: return "en";
            case AppLanguage.Japanese: return "ja";
            default: return "system";
        }
    }

    static int Resolve(AppLanguage setting)
    {
        switch (setting)
        {
            case AppLanguage.Chinese: return 0;
            case AppLanguage.English: return 1;
            case AppLanguage.Japanese: return 2;
        }
        string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (language == "zh") return 0;
        if (language == "ja") return 2;
        return 1;
    }
}
