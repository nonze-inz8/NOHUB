using System;
using System.Runtime.InteropServices;

namespace NOHub.ClientGuard
{
    /// <summary>
    /// Honest Windows AMSI wrapper (Attack #67).
    /// Never collapses ProviderUnavailable / ScanFailed / Unknown into a clean verdict.
    /// </summary>
    public static class AmsiScanner
    {
        private const int AmsiResultClean = 0;
        private const int AmsiResultNotDetected = 1;
        private const int AmsiResultDetected = 32768;

        [DllImport("amsi.dll", EntryPoint = "AmsiInitialize", CharSet = CharSet.Unicode)]
        private static extern int AmsiInitialize(string appName, out IntPtr amsiContext);

        [DllImport("amsi.dll", EntryPoint = "AmsiUninitialize")]
        private static extern void AmsiUninitialize(IntPtr amsiContext);

        [DllImport("amsi.dll", EntryPoint = "AmsiOpenSession")]
        private static extern int AmsiOpenSession(IntPtr amsiContext, out IntPtr session);

        [DllImport("amsi.dll", EntryPoint = "AmsiCloseSession")]
        private static extern void AmsiCloseSession(IntPtr amsiContext, IntPtr session);

        [DllImport("amsi.dll", EntryPoint = "AmsiScanBuffer", CharSet = CharSet.Unicode)]
        private static extern int AmsiScanBuffer(
            IntPtr amsiContext,
            byte[] buffer,
            uint length,
            string contentName,
            IntPtr session,
            out int result);

        public static AmsiState ScanBuffer(byte[] data, string contentName)
        {
            if (!OperatingSystem.IsWindows())
                return AmsiState.ProviderUnavailable;
            if (data == null || data.Length == 0)
                return AmsiState.NotScanned;

            // Cap single buffer scan at 32 MB for responsiveness
            byte[] target = data;
            if (data.Length > 32 * 1024 * 1024)
                return AmsiState.NotScanned;

            IntPtr ctx = IntPtr.Zero;
            IntPtr session = IntPtr.Zero;
            try
            {
                int hr = AmsiInitialize("NOHub.ClientGuard", out ctx);
                if (hr != 0 || ctx == IntPtr.Zero)
                    return AmsiState.ProviderUnavailable;

                hr = AmsiOpenSession(ctx, out session);
                if (hr != 0)
                    return AmsiState.ScanFailed;

                hr = AmsiScanBuffer(ctx, target, (uint)target.Length, contentName ?? "mod_artifact", session, out int result);
                if (hr != 0)
                    return AmsiState.ScanFailed;

                if (result >= AmsiResultDetected)
                    return AmsiState.MalwareDetected;
                if (result == AmsiResultClean || result == AmsiResultNotDetected)
                    return AmsiState.NoDetection;

                return AmsiState.Unknown;
            }
            catch (DllNotFoundException)
            {
                return AmsiState.ProviderUnavailable;
            }
            catch
            {
                return AmsiState.ScanFailed;
            }
            finally
            {
                if (ctx != IntPtr.Zero)
                {
                    if (session != IntPtr.Zero)
                    {
                        try { AmsiCloseSession(ctx, session); } catch { }
                    }
                    try { AmsiUninitialize(ctx); } catch { }
                }
            }
        }
    }
}
