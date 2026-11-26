If WScript.Arguments.Count < 2 Then WScript.Quit 1
exe = WScript.Arguments(0)
outFile = WScript.Arguments(1)
Set shell = CreateObject("WScript.Shell")
cmd = "cmd /d /c """"" & exe & """ -p /usage --output-format json > """ & outFile & """ 2>nul"""
exitCode = shell.Run(cmd, 0, True)
WScript.Quit exitCode
