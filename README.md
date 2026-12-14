# UE Build Monitor

Windows 10 / 11，使用系统自带的 .NET Framework 4.8。只需复制 UEBuildMonitor.exe，双击一次即可常驻当前会话。无需配置引擎目录或更改编译命令。重复启动不会多开。

- 右下角浮窗不会抢焦点。× 隐藏本次任务，双击托盘图标可恢复。双击卡片用记事本打开对应日志。
- 右键托盘可以打开最近日志、切换登录启动或退出。登录启动仅写入当前用户的 Run 项，默认关闭。移动或删除程序前请先取消勾选。
- 成功后停留 4 秒，其他结果停留 12 秒。百分比按已完成动作数计算，预计时间按平均速度估算，链接耗时会影响精度。

## 监控范围

监测当前 Windows 会话中可读取命令行的 UnrealBuildTool.exe 和 dotnet 托管的 UnrealBuildTool.dll。支持通过 IDE、Build.bat、UAT 和 Live Coding 启动的这两种进程。过滤生成工程文件、查询和清理等非构建模式。独立的着色器编译、Cook、打包进度和其他机器上的进程不在范围内。

优先读 -Log 指定的绝对路径，其次尝试源码引擎 Engine\Programs\UnrealBuildTool\Log.txt 和安装版 %LOCALAPPDATA%\UnrealBuildTool\Log.txt。相对日志路径按 Engine\Source 推断。无法读取进度时显示已用时间，退出时依据日志结果或进程退出码判断。并行构建建议使用独立日志。多个进程共用同一文件、权限不同、短于空闲轮询间隔（约 0.85 秒）的任务可能无法准确跟踪。

## 源码

退出托盘程序后运行 .\build.ps1 重新编译。运行 .\test.ps1 执行解析与双进程测试，可追加历史成功构建日志的路径用于回放。测试进程只向临时目录写入模拟日志。
