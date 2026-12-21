' 运维总管 —— 启动「自动更新守护」（隐藏窗口，后台运行）
Option Explicit
Dim sh, fso, here, ps1
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
here = fso.GetParentFolderName(WScript.ScriptFullName)
ps1 = fso.BuildPath(here, "auto_build.ps1")
' 开机自启时脚本在「启动」文件夹里，这里写死主目录
If Not fso.FileExists(ps1) Then ps1 = "D:\豆包项目\Windows\运维总管\auto_build.ps1"
sh.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & ps1 & """", 0, False
