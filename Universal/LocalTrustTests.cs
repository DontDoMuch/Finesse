#if FINESSE_LOCAL
using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

internal static class LocalTrustTests
{
    private static void Check(bool result)
    {
        if (!result) throw new Exception("Trust check failed");
    }

    internal static void Run()
    {
        foreach (var model in DeviceProfile.Supported)
        {
            if (DeviceProfile.IsNative(model.Name))
            {
                Check(!LocalCatalog.MatchesTemplate(new byte[0], model.Name, c => true));
                Check(LocalCatalog.Reusable(".", model.Name) == null);
                continue;
            }
            var first = CatalogSigning.SignContent(LocalRelease.Template(model.Name), () => {});
            var second = CatalogSigning.SignContent(LocalRelease.Template(model.Name), () => {});
            Check(LocalRelease.Digest(first) != LocalRelease.Digest(second));
            Check(LocalCatalog.MatchesTemplate(first, model.Name, c => true));
            Check(LocalCatalog.MatchesTemplate(second, model.Name, c => true));
            Check(!LocalCatalog.MatchesTemplate(first, model.Name, c => false));
            foreach (var other in AmdCandidate.Profiles)
                if (other != model.Name) Check(!LocalCatalog.MatchesTemplate(first, other, c => true));
            Check(!LocalCatalog.MatchesTemplate(LocalRelease.Template(model.Name), model.Name, c => true));
            first[first.Length - 1] ^= 1;
            bool accepted = false;
            try { accepted = LocalCatalog.MatchesTemplate(first, model.Name, c => true); }
            catch (System.Security.Cryptography.CryptographicException) { }
            Check(!accepted);
        }
        Console.WriteLine("PASS Finesse.CatalogIdentity.v1");
        var signed = CatalogSigning.SignContent(LocalRelease.Template("Legion Go 1"), () => {});
        var cms = new SignedCms();
        cms.Decode(signed);
        cms.CheckSignature(true);
        var cert = cms.SignerInfos[0].Certificate;
        Check(!cert.HasPrivateKey && Math.Abs((cert.NotAfter.ToUniversalTime() - DateTime.UtcNow.AddYears(5)).TotalMinutes) < 3);
        LocalRelease.RequireCurrent(cert, DateTime.UtcNow.AddDays(31));
        LocalRelease.RequireCurrent(cert, cert.NotAfter.ToUniversalTime());
        bool expired = false;
        try { LocalRelease.RequireCurrent(cert, cert.NotAfter.ToUniversalTime().AddSeconds(1)); }
        catch (InvalidDataException) { expired = true; }
        Check(expired);
        string digest = LocalRelease.Digest(cert.RawData), hash = LocalRelease.Digest(signed);
        string record = digest + hash;
        foreach (var existing in new [] { StoreName.Root, StoreName.TrustedPublisher })
        {
            bool rejected = false;
            try { LocalTrust.Register(n => n == existing, () => Check(false), n => Check(false)); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected);
        }
        for (int count = 0; count <= 2; count++)
        {
            string intent = null;
            var entries = new HashSet<StoreName>();
            try {
                LocalTrust.Register(entries.Contains, () => intent = record, name => {
                    Check(intent == record);
                    if (entries.Count == count) throw new IOException();
                    entries.Add(name);
                });
            } catch (IOException) {}
            Check(intent == record && entries.Count == count);
            bool keep = LocalTrust.Reconcile(intent, h => { Check(h == hash); return false; },
                (n, d) => { Check(d == digest); entries.Remove(n); }, () => intent = null);
            Check(!keep && intent == null && entries.Count == 0);
        }
        bool cleared = false;
        try { LocalTrust.Reconcile("bad", h => false, (n,d) => Check(false), () => cleared = true); Check(false); }
        catch (InvalidDataException) {}
        try { LocalTrust.Reconcile(record, h => { throw new IOException(); }, (n,d) => Check(false), () => cleared = true); Check(false); }
        catch (IOException) {}
        try { LocalTrust.Reconcile(record, h => false, (n,d) => { throw new IOException(); }, () => cleared = true); Check(false); }
        catch (IOException) {}
        Check(!cleared);
        Check(LocalTrust.Reconcile(record, h => h == hash, (n,d) => Check(false), () => cleared = true) && cleared);
        Console.WriteLine("PASS: signed 5-year template, expiry, prior trust, 0/1/2 writes, invalid journal, probe and deletion errors, published catalog.");
    }
}
#endif
