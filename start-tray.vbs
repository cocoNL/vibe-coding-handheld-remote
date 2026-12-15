Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
sh.CurrentDirectory = dir
exe = fso.BuildPath(dir, "VibeRemote.exe")
If Not fso.FileExists(exe) Then
    sh.Run "cmd /c """ & fso.BuildPath(dir, "build.bat") & """", 1, True
End If
If fso.FileExists(exe) Then
    sh.Run """" & exe & """", 0, False
End If
