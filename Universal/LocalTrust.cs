#if FINESSE_LOCAL
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using Microsoft.Win32;

// Only elevated workers use the machine journal. Never take cleanup targets from Downloads.
internal sealed class LocalTrust : IDisposable
{
    private const string Key = @"SOFTWARE\BYOF.Finesse.Go1.Staging";
    private const string Pending = "PendingV1";
    private readonly Mutex gate = new Mutex(false, @"Global\BYOF.Finesse.Go1.Staging.v1");
    private RegistryKey journal;
    private bool held;
    private string intent;
    private static readonly StoreName[] Stores = { StoreName.Root, StoreName.TrustedPublisher };

    internal LocalTrust()
    {
        try
        {
            try { held = gate.WaitOne(0); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Another Finesse staging operation is in progress.");
            journal = Registry.LocalMachine.CreateSubKey(Key);
            Recover();
        }
        catch { Close(); throw; }
    }

    internal static void RecoverPending()
    {
        using (var key = Registry.LocalMachine.OpenSubKey(Key))
            if (key == null || key.GetValue(Pending) == null) return;
        using (new LocalTrust()) { }
    }

    internal static void ValidateRecord(string record)
    {
        if (record == null || record.Length != 128 || record.Any(c => !Uri.IsHexDigit(c) || Char.IsLower(c)))
            throw new InvalidDataException("Invalid pending Finesse trust record. No trust entries changed.");
    }

    // A failed probe or a failed deletion must leave the intent available for retry.
    internal static bool Reconcile(string record, Func<string, bool> published,
        Action<StoreName, string> remove, Action clear)
    {
        ValidateRecord(record);
        bool keep = published(record.Substring(64));
        if (!keep)
            foreach (var name in Stores) remove(name, record.Substring(0, 64));
        clear();
        return keep;
    }

    internal static bool Published(string hash)
    {
        // An orphaned child can outlive its elevated parent. Defer until import has stopped.
        bool busy = false;
        foreach (var p in Process.GetProcessesByName("pnputil"))
            using (p) { if (!p.HasExited) busy = true; }
        if (busy) throw new IOException("Windows is processing drivers. Retry Finesse when it finishes.");
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        var supported = AmdCandidate.Profiles.Select(p => AmdCandidate.ExpectedFiles(p)["u0206916.inf"]).ToArray();
        foreach (string file in Directory.EnumerateFiles(folder, "oem*.inf"))
        {
            string expected = DriverBackup.Hash(file); if (!supported.Contains(expected)) continue;
            string inf = DriverBackup.ResolveDriverStoreInf(Path.GetFileName(file));
            string cat = Path.Combine(Path.GetDirectoryName(inf), "u0206916.cat");
            DriverBackup.RequireOrdinaryPath(cat);
            if (DriverBackup.Hash(inf) != expected) throw new IOException("Inconsistent Windows driver store.");
            if (DriverBackup.Hash(cat) == hash) return true;
        }
        return false;
    }

    private static X509Certificate2 Find(X509Store store, string digest)
    {
        return store.Certificates.Cast<X509Certificate2>().SingleOrDefault(c =>
            c.Subject == "CN=BYOF Finesse Catalog Preview" && c.Issuer == c.Subject &&
            LocalRelease.Digest(c.RawData) == digest);
    }

    internal static bool InBothStores(X509Certificate2 cert)
    {
        string digest = LocalRelease.Digest(cert.RawData);
        foreach (var name in Stores)
            using (var store = new X509Store(name, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                var match = Find(store, digest);
                if (match == null || match.HasPrivateKey) return false;
            }
        return true;
    }

    private static void Remove(StoreName name, string digest)
    {
        using (var store = new X509Store(name, StoreLocation.LocalMachine))
        {
            store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);
            var cert = Find(store, digest);
            if (cert == null) return;
            if (cert.HasPrivateKey) throw new InvalidDataException("Unexpected private key in trust store.");
            store.Remove(cert);
            if (Find(store, digest) != null) throw new IOException("Finesse trust cleanup needs another attempt.");
        }
    }

    private void Clear()
    {
        journal.DeleteValue(Pending, true);
        journal.Flush();
        intent = null;
    }

    private void Recover()
    {
        object value = journal.GetValue(Pending);
        if (value != null) Reconcile(value as string, Published, Remove, Clear);
    }

    internal static void Register(Func<StoreName, bool> exists, Action persist, Action<StoreName> add)
    {
        if (Stores.Any(exists)) throw new InvalidDataException("The new catalog certificate already exists.");
        persist();
        foreach (var name in Stores) add(name);
    }

    internal void Add(X509Certificate2 signer, string catalog, Action<StoreName> added)
    {
        string digest = LocalRelease.Digest(signer.RawData);
        string record = digest + catalog;
        ValidateRecord(record);
        Register(name => {
            using (var store = new X509Store(name, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadOnly);
                return Find(store, digest) != null;
            }
        }, () => {
            journal.SetValue(Pending, record, RegistryValueKind.String);
            journal.Flush();
            intent = record;
        }, name => {
            using (var store = new X509Store(name, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadWrite);
                store.Add(signer);
                if (Find(store, digest) == null) throw new IOException("The catalog trust entry was not saved.");
                added(name);
            }
        });
    }

    internal void Confirm()
    {
        string record = intent;
        if (!Reconcile(record, Published, Remove, Clear))
            throw new IOException("Windows did not publish the exact signed device catalog.");
        // Only a completed install can establish cleanup ownership. Never infer it
        // from a certificate subject or an editable report in Downloads.
        using (var owned = journal.CreateSubKey("OwnedV1"))
        {
            owned.SetValue(record.Substring(0, 64), record.Substring(64), RegistryValueKind.String);
            owned.Flush();
        }
    }

    private void Close()
    {
        try { if (journal != null) journal.Dispose(); }
        finally { if (held) gate.ReleaseMutex(); gate.Dispose(); }
    }

    public void Dispose()
    {
        try { if (intent != null) Recover(); }
        finally { Close(); }
    }
}
#endif
