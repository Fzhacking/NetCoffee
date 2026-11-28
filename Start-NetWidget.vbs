' Starts NetWidget.ps1 with no console window. Double-click this, or let the Startup shortcut call it.
Set sh  = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File """ & dir & "\NetWidget.ps1"""
sh.Run cmd, 0, False
