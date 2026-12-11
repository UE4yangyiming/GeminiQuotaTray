namespace GeminiQuotaTray;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\GeminiQuotaTray_SingleInstance_Mutex";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // 已有实例在运行，避免托盘出现重复图标
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplicationContext());
    }
}
