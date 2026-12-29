using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

// One transient, process-bound channel. No shell commands, services or stored credentials.
internal sealed class InstallSession : IDisposable
{
    internal enum Step : byte { Backup = 1, Stage, Activate, Components, Software, Preferences, Repair, Modes, ResetModes, ResumeModes = 11, UpdateExisting }
    private const int Limit = 32768;
    private const int IdleMilliseconds = 15 * 60 * 1000;
    private NamedPipeServerStream pipe;
    private Process worker;
    private readonly object gate = new object();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);

    internal static bool Allowed(Step previous, Step next, int count)
    {
        if (next <= previous || (previous == Step.Backup && next != Step.Stage && next != Step.Activate)) return false;
        switch (next)
        {
            case Step.Repair: return previous == 0 && count == 4;
            case Step.Modes: case Step.ResetModes: case Step.ResumeModes:
            case Step.UpdateExisting: case Step.Preferences: return previous == 0 && count == 2;
            case Step.Backup: return count == 2 || count == 4;
            case Step.Stage: return count == 4;
            case Step.Activate: return count == 6;
            case Step.Components: return count == 3 && previous != Step.Stage;
            case Step.Software: return (count == 2 || count == 3) && previous != Step.Stage;
            default: return false;
        }
    }

    internal sealed class Sequence
    {
        private Step previous, authorized;
        private string backupDevice;

        // An operation-specific backup can share the same elevated worker only
        // with the exact action, adapter and driver the user just approved.
        private bool MatchesApproval(Step next, string[] values)
        {
            if (next!=authorized || !Allowed(0,next,values.Length) || values.Any(String.IsNullOrEmpty))return false;
            switch(next)
            {
                case Step.Repair: return values[1]==backupInf && values[2]==backupDevice;
                case Step.Components: return values[0]==backupInf;
                case Step.UpdateExisting: case Step.Software: return values[0]==backupInf && values[1]==backupDevice;
                case Step.Preferences: case Step.Modes: case Step.ResetModes: case Step.ResumeModes:
                    return values[0]==backupDevice && values[1]==backupInf;
                default: return false;
            }
        }

        private string catalog, inf, instance, backupInf;
#if FINESSE_LOCAL
        internal void BindSignedCatalog(string hash)
        {
            if (previous != Step.Stage || !AmdCandidate.Profiles.Any(p => catalog == LocalRelease.HashFor(p)) || hash.Length != 64)
                throw new InvalidDataException("Unexpected local catalog binding.");
            catalog = hash;
        }
#endif

        internal bool Accept(Step step, string[] fields)
        {
            if (previous==Step.Backup && authorized!=0)
            {
                if(!MatchesApproval(step,fields))return false;
                previous=step;
                inf=backupInf;
                instance=backupDevice;
                return true;
            }
            if (!Allowed(previous, step, fields.Length) || fields.Any(String.IsNullOrEmpty)) return false;
            if (step==Step.Backup)
            {
                backupInf=fields[0];
                if(fields.Length==4)
                {
                    backupDevice=fields[2];
                    if(!Enum.TryParse(fields[3],out authorized) || authorized==0 ||
                        !Enum.IsDefined(typeof(Step),authorized))return false;
                }
            }
            if (step == Step.Stage) catalog = fields[3];
            if (step == Step.Activate)
            {
                // Existing staged packages skip Stage. Require the backed-up display binding
                // and let ActivationPreview revalidate the receipt, catalog and current device.
                if (backupInf != null && !String.Equals(backupInf, fields[4], StringComparison.OrdinalIgnoreCase)) return false;
                if (catalog != null && catalog != fields[2]) return false;
                inf = fields[1];
                catalog = fields[2];
                instance = fields[3];
            }
            if (step == Step.Components || step == Step.Software)
            {
                if (inf != null && !String.Equals(inf, fields[0], StringComparison.OrdinalIgnoreCase)) return false;
                if (step == Step.Components && catalog != null && catalog != fields[1]) return false;
                if (step == Step.Software && instance != null && instance != fields[1]) return false;
                inf = fields[0];
            }
            previous = step;
            return true;
        }
    }

    private static string PipeName(Guid id) { return "Finesse.Install." + id.ToString("N"); }

    private void Connect()
    {
        var id = Guid.NewGuid();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        using (var user = WindowsIdentity.GetCurrent())
            acl.AddAccessRule(new PipeAccessRule(user.User, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance | PipeAccessRights.Synchronize, AccessControlType.Allow));
        pipe = new NamedPipeServerStream(PipeName(id), PipeDirection.InOut, 1, PipeTransmissionMode.Message,
            PipeOptions.Asynchronous, Limit, Limit, acl);
        var pending = pipe.BeginWaitForConnection(null, null);
        using (var self = Process.GetCurrentProcess())
            worker = FinesseRuntime.StartElevatedWorker("--install-session " + id.ToString("N") + " " + self.Id);
        if (worker == null) throw new IOException("The installation helper did not start.");
        using (var ready = pending.AsyncWaitHandle)
        {
            for (int i = 0; !ready.WaitOne(200); i++)
                if (worker.HasExited || i >= 149) throw new IOException("The installation helper did not connect.");
            pipe.EndWaitForConnection(pending);
        }
        int client;
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out client) || client != worker.Id || worker.HasExited)
            throw new IOException("Unexpected installation helper.");
    }

    internal int Run(Step step, params string[] values)
    {
        if (!Allowed(0, step, values.Length) || values.Any(v => String.IsNullOrEmpty(v) || v.Contains("\0")))
            throw new InvalidDataException("Invalid installation request.");
        byte[] packet = Encoding.UTF8.GetBytes(((byte)step).ToString() + "\0" + String.Join("\0", values));
        if (packet.Length > Limit) throw new InvalidDataException("Installation request too large.");
        lock (gate)
        {
            try
            {
                if (worker != null && worker.HasExited) Dispose();
                if (pipe == null) Connect();
                byte[] reply = new byte[4];
                try
                {
                    pipe.Write(packet, 0, packet.Length);
                    if (pipe.Read(reply, 0, reply.Length) != 4 || !pipe.IsMessageComplete)
                        throw new EndOfStreamException();
                }
                catch (IOException ex)
                {
                    // The worker may already have committed the change. Never resend it.
                    throw new IOException(Strings.Get("sessionLost"), ex);
                }
                int code = BitConverter.ToInt32(reply, 0);
                if (code != 0 || step == Step.Software || step == Step.Repair || step == Step.Modes || step == Step.ResetModes || step == Step.ResumeModes || step == Step.UpdateExisting) Dispose();
                return code;
            }
            catch { Dispose(); throw; }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (pipe != null) pipe.Dispose();
            if (worker != null) worker.Dispose();
            pipe = null;
            worker = null;
        }
    }

    private static int Execute(Step step, string[] a)
    {
        switch (step)
        {
            case Step.Repair: return AdrenalinRollback.RunRepair(a[0], a[1], a[2], a[3]);
            case Step.Modes: case Step.ResetModes: return HandheldModes.Run(a[0], a[1], step == Step.ResetModes);
            case Step.ResumeModes: return HandheldModes.Resume(a[0],a[1]);
            case Step.UpdateExisting: return AdrenalinPreview.UpdateExisting(a[0],a[1]);
            case Step.Preferences: return AdapterPreferences.Apply(a[0], a[1]);
            case Step.Backup: return DriverBackup.RunWorker(a[0], a[1], a.Length==4 ? a[2] : null);
#if !FINESSE_LOCAL
            case Step.Stage: return StagingPreview.Run(a[0], a[1], a[2], a[3]);
#endif
            case Step.Activate: return ActivationPreview.RunWorker(a[0], a[1], a[2], a[3], a[4], a[5]);
            case Step.Components: return DeviceProbe.InstallGraphicsChildren(a[0], a[1], a[2]);
            case Step.Software: return AdrenalinPreview.Install(a[0], a[1], a.Length == 3 ? a[2] : null);
            default: return 87;
        }
    }

    internal static int Serve(string token, string processId, Func<Step, string[], int> testHandler = null)
    {
        Guid id;
        int pid;
        if (!Guid.TryParseExact(token, "N", out id) || !Int32.TryParse(processId, out pid) || pid <= 0) return 87;
        try
        {
            using (var identity = WindowsIdentity.GetCurrent())
                if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
            using (var parent = Process.GetProcessById(pid))
            using (var self = Process.GetCurrentProcess())
            using (var client = new NamedPipeClientStream(".", PipeName(id), PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous))
            {
                if (parent.SessionId != self.SessionId || !String.Equals(parent.MainModule.FileName,
                    self.MainModule.FileName, StringComparison.OrdinalIgnoreCase)) return 5;
                client.Connect(10000);
                int server;
                if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out server) || server != pid || parent.HasExited)
                    return 5;
                client.ReadMode = PipeTransmissionMode.Message;
                var sequence = new Sequence();
                byte[] buffer = new byte[Limit];
                while (!parent.HasExited)
                {
                    int length;
                    var pending = client.BeginRead(buffer, 0, buffer.Length, null, null);
                    using (var ready = pending.AsyncWaitHandle)
                    {
                        if (!ready.WaitOne(IdleMilliseconds)) return 0;
                        length = client.EndRead(pending);
                    }
                    if (length == 0) return 0;
                    if (!client.IsMessageComplete || parent.HasExited) return 13;
                    string[] parts = new UTF8Encoding(false, true).GetString(buffer, 0, length).Split('\0');
                    byte number;
                    var fields = parts.Skip(1).ToArray();
                    if (!Byte.TryParse(parts[0], out number) || !sequence.Accept((Step)number, fields)) return 87;
                    var step = (Step)number;
                    int code;
                    try {
#if FINESSE_LOCAL
                        if (testHandler == null && step != Step.Repair) LocalTrust.RecoverPending();
                        if (step == Step.Stage && testHandler == null)
                            code = StagingPreview.Run(fields[0], fields[1], fields[2], fields[3], sequence.BindSignedCatalog);
                        else
#endif
                            code = (testHandler ?? Execute)(step, fields);
                    }
                    catch (MsiReadException ex) { Debug.WriteLine(ex); code = MsiReadException.ExitCode; }
                    catch (Exception ex) { Debug.WriteLine(ex); code = 1; }
                    client.Write(BitConverter.GetBytes(code), 0, 4);
                    if (code != 0 || step == Step.Software || step == Step.Preferences || step == Step.Repair || step == Step.Modes || step == Step.ResetModes || step == Step.ResumeModes || step == Step.UpdateExisting) return code;
                }
            }
            return 0;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return 13; }
    }
}
