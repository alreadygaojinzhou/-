# 自动输入助手（AutoInput）

> 某些网站无法进行复制粘贴，该小软件用于节省打字时间。

后台常驻的小工具：点一次「准备输入」，**下一次点击文本框就自动把文字输进去，用完即停**，不会误触发。

## 用法

1. 运行 `AutoInput.exe`（绿色免安装，屏幕右下角出现托盘图标）
2. 右键托盘图标 → **「准备输入」**（或先点「设置内容」把要输入的文字写好）
3. 点进任意文本框 → 自动输入一次
4. 想再输一次？再点一次「准备输入」

详细操作见 [使用说明.txt](使用说明.txt)。

## 为什么不会误触发

不是靠"焦点变化"猜的，而是装了一个**全局鼠标钩子**——只有你真的按下左键、且点中的是文本框、且在此之前已点过「准备输入」，才会输入。鼠标掠过、菜单关闭后的焦点还原、Tab 切换，一概不触发。

## 功能特性

- 一次一用：准备 → 点击 → 输入一次 → 自动失效
- 内容来自 `auto-input.txt` 或剪贴板，UTF-8 / GBK 自动识别，保存立即生效
- `Ctrl+Alt+F9` 暂停/恢复；托盘菜单可切换「粘贴」方式输入（中文更稳）
- 自动跳过密码框，点按钮、菜单不会误输入

## 构建（无需安装任何环境）

Windows 自带 .NET Framework 编译器：

```
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:winexe -out:AutoInput.exe -win32manifest:app.manifest -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll" -r:"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll" AutoInput.cs
```

## 文件清单

| 文件 | 说明 |
|---|---|
| `AutoInput.cs` | 全部源码（单文件：WinForms 界面 + UI Automation + Win32） |
| `app.manifest` | 高清屏 DPI 适配清单 |
| `auto-input.txt` | 自动输入的内容（可改，程序缺失时自动创建） |
| `使用说明.txt` | 用户操作手册 |