# CaretType Windows 原型

CaretType 在选中的输入位置分批提交文字。控制窗口通过进程间通道把一批文本交给目标应用内激活的 Windows TSF 文本服务，写入确认后才推进。点「开始」时会移动并点击鼠标一次以定位插入点。键盘监听只用于接收 Esc 暂停。

## 在 Windows x64 构建和注册

1. 使用有仓库访问权限的 GitHub 账号克隆源码。测试机需要 .NET Framework 4.8、Visual Studio 或 Build Tools 的「使用 C++ 的桌面开发」工作负载和 Windows SDK。
2. 在 **x64 Native Tools Command Prompt for Visual Studio** 运行以下命令。编译后，EXE、DLL 和应用配置位于 `out\`。

   ```bat
   git clone https://github.com/dboycht/caret-type.git
   cd caret-type
   build.cmd
   ```

3. 同一 Windows 测试账号用管理员 PowerShell 进入仓库目录，运行以下命令。保持 DLL 在原位置，直到注销。如果输入切换菜单里尚未出现 CaretType，检查 Windows 输入语言是否有英语（美国），再重新登录测试账号。

   ```powershell
   & "$env:WINDIR\System32\regsvr32.exe" (Resolve-Path .\out\CaretTypeTsf.dll).Path
   ```

4. 在普通权限终端分别运行 `out\CaretType.exe` 和 `out\CaretType.exe --test`，打开主窗口和原生禁粘贴测试窗。管理员终端用于注册 DLL。从管理员终端启动的测试窗可能会拒绝普通权限主程序发出的定位点击。用 64 位桌面浏览器打开仓库内的 `paste-test.html` 可以做网页对照。

## 验收

1. **对照粘贴。** 原生测试窗拒绝 Ctrl+V、Shift+Insert 和右键粘贴，英文手打应成功。浏览器测试页左框应能粘贴、右框应显示「已拦截粘贴」。
2. **拖动定位。** 先在目标窗内用 Win+Space 选中 CaretType。回到主窗填入测试文字，按住 **Drag to target**，此时鼠标指针变成十字。在输入框的目标位置松开，鼠标恢复普通指针，目标处留下蓝色准星。回主窗点 **Start**，确认鼠标定位后文字自行出现，字序和光标位置正确。
3. **暂停和续输。** 在发送过程中按 Esc，确认不再追加。保持原输入框及插入点，回主窗点 **Resume**，确认从已确认位置接上。使用长文本再测一次 Alt+Tab 离开目标，确认另一窗口无文本。
4. **换行和速度。** 先试两行相邻的文本，目标应正好有两行。再试原文包含一个空行或末尾换行的文本，确认两种间隔下都保留原有行数。默认间隔是 35 ms。设为 0 会合并相邻的文字分批提交，每个换行仍单独提交，用较长文本确认没有漏字或重字。
5. **兼容性。** 依次记录原生测试窗、记事本、浏览器左框、浏览器右框的结果。若只等待确认、报 HRESULT 或仅有一段成功，请记录系统版本、目标应用版本、输入配置和界面提示。

此版只构建 x64 DLL，要求目标进程能加载该输入配置。窗口拾取以 Win32 窗口和 TSF 文档焦点为依据。网页里多个输入框可能共用同一个窗口句柄及编辑上下文，切换同页控件后的停写行为是实测项。续输要求原输入框和原插入位置，浏览器沙盒和安装权限仍需实机验证。

## 注销

先切回原输入法并关闭原型和测试目标。在管理员 PowerShell 进入该目录并运行：

```powershell
& "$env:WINDIR\System32\regsvr32.exe" /u (Resolve-Path .\out\CaretTypeTsf.dll).Path
```

注销后可清理 `out/`。测试数据仅保留在运行时内存和目标文本框中。
