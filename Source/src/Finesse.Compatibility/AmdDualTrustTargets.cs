namespace Finesse.Compatibility;

/// <summary>
/// Fourteen byte-identical original AMD 26.11.1 graphics targets from frozen
/// M115/M191 evidence. Paths and SHA-256 hashes only; NO vendor file bytes.
/// These are the members that must be covered by both the authentic Microsoft
/// AMD catalog and the locally signed candidate catalog.
/// </summary>
public static class AmdDualTrustTargets
{
    public sealed record CriticalTarget(string Relative, string OriginalSha256);

    public static IReadOnlyList<CriticalTarget> For26111 { get; } =
        Array.AsReadOnly(new[]
        {
            new CriticalTarget("B026778/amdkmdag.sys",
                "34B18AB97C75010F91128F5B802C9D8A3CFC6B9DAE586A8B42FD4A00738EB04D"),
            new CriticalTarget("B026778/amdxc32.dll",
                "57925EE7EC45E80F3F5B790CD8D9E659BE5CE6E3644D564576B18681EA3372EB"),
            new CriticalTarget("B026778/amdxc64.dll",
                "5090826B251CD75CFB4F8583EE744089382B5C88CE62D78A46128AED0B8CF33B"),
            new CriticalTarget("B026778/amdxcffx64.dll",
                "95176889A16DFDC1F1DFF4C3C535301065F2DC1761519A0C92FE2067EDBC6218"),
            new CriticalTarget("B026778/amdxcstub32.dll",
                "4BE84D867B1C8498B0EE87766CCCC418AA0AB23781EB8760D3E7CE3FAEF526ED"),
            new CriticalTarget("B026778/amdxcstub64.dll",
                "A1ECD9EBB80051466506FA6157E9F7BF3EEF47E84D87E17733CED88931527929"),
            new CriticalTarget("B026778/amdxn32.dll",
                "E380026DC2B1D0F8D062DF73BB00461B444DA41C783FFED6CD10864B31162C4C"),
            new CriticalTarget("B026778/amdxn64.dll",
                "4B549B0D6797B06B8FA6320A12AD4A3FCDA190F8051D43E86DCC234D654E2D18"),
            new CriticalTarget("B026778/amdxx32.dll",
                "EBC9E0E94D1CD6B381273D393711174126E342635A2408494F4462178AB2B5BD"),
            new CriticalTarget("B026778/amdxx64.dll",
                "FEBA81C1AEB68C56FBB1E7259BA00575041046BC2D14E4301DCF6CEAF1B4ED57"),
            new CriticalTarget("B026778/atidx9loader32.dll",
                "12A3258AF62169B12B7B527A6416EB7067D6347DF1B72C34426FB70A2737E81D"),
            new CriticalTarget("B026778/atidx9loader64.dll",
                "45D55B3E40940567FE240F37EBB67A47C71DDD712A8C57FDD5002556B3E38F2A"),
            new CriticalTarget("B026778/atidxxstub32.dll",
                "D5778A0C93DA7499EA11C731DB719FCD21E0A8E3AC6E9721059CC9310F4BAF52"),
            new CriticalTarget("B026778/atidxxstub64.dll",
                "B15E0AF75AC379D5C723F1FE46C4E8A7FA01D5C5AA7E922A708914D62311B804")
        });

    public static IReadOnlyList<CriticalTarget> For26112 { get; } =
        Array.AsReadOnly(new[]
        {
            new CriticalTarget("B026806/amdkmdag.sys",
                "84BF65785C9D59206D9800915FDD4B4A5CF13A702836347124328E7A780F57CD"),
            new CriticalTarget("B026806/amdxc32.dll",
                "0370F2146F85F97CCC7F4A914A4896A3B2348DD39502B863B196D3C0D2EBE4D5"),
            new CriticalTarget("B026806/amdxc64.dll",
                "67B564E684796142371AF3BF5BA04055FD9301FD3501F508113FA9EF0034B779"),
            new CriticalTarget("B026806/amdxcffx64.dll",
                "E892012E6CCD53ED51986B9EAD9CB10D965E28CE1F45E6FF80BCF3474636AD36"),
            new CriticalTarget("B026806/amdxcstub32.dll",
                "9FA0B2216D2E4869F933977F9AC36DBB3E01625FE1064820D5B4F52893DE5605"),
            new CriticalTarget("B026806/amdxcstub64.dll",
                "EF70BD34D70AAE8D3C815CEE1044D7D75FFC7D10FB64B80CBF6F6F322461348C"),
            new CriticalTarget("B026806/amdxn32.dll",
                "CBBBCEB7273BE59C4D0EE9ED81CCADDB6749167EEEB4380EF6E12B0165A0F5C4"),
            new CriticalTarget("B026806/amdxn64.dll",
                "D29A8164417222E29E17F6DE48AAC2DBB2B2383FD32AE3089F49A29B763BF9DE"),
            new CriticalTarget("B026806/amdxx32.dll",
                "455F2BD9908951814AE2591F16D571B2723EA6639D9CBDB0072E6960E1FD0FEC"),
            new CriticalTarget("B026806/amdxx64.dll",
                "B3FD6EF2DE66524667D8962A5B535FC1421F53A5AD876497567C9D8563CE7FD3"),
            new CriticalTarget("B026806/atidx9loader32.dll",
                "D5C2930B3D4B76FDE80B47C2E9C5B7C3BE20C1B5419FE973EBA1C8F985D0B0D4"),
            new CriticalTarget("B026806/atidx9loader64.dll",
                "F6B0DDA0A67C49CA580B1AAAFDCB3874014142650A9CE8EB310D9FD198CD2C7A"),
            new CriticalTarget("B026806/atidxxstub32.dll",
                "C92AC0AED523F1C6C2F5AD8459C6B4B507D40DA3F908F1ABDA02203ECF9B1117"),
            new CriticalTarget("B026806/atidxxstub64.dll",
                "7042D81CC1549FF9339A07427DB8F9A7BD0B8294F7F381D1C352E40211B48661")
        });

    internal static IReadOnlyList<CriticalTarget> DesktopTargets =>
        FinesseRelease.Is26112 ? For26112 : For26111;

    public static void VerifySourceInventory(
        AmdVerifiedSourceInventory original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.CanonicalSha256 !=
            Amd26111SourceInventory.PinnedOriginalManifestSha256 ||
            For26111.Count != 14 ||
            For26111.Select(x => x.Relative).Distinct(
                StringComparer.OrdinalIgnoreCase).Count() != 14)
            throw new InvalidDataException("FINESSE_14_TARGETS_OR_SOURCE_MANIFEST_INVALID");
        var files = original.Entries.ToDictionary(
            entry => entry.Relative, entry => entry.Sha256,
            StringComparer.OrdinalIgnoreCase);
        foreach (CriticalTarget target in For26111)
            if (!files.TryGetValue(target.Relative, out string? sha) ||
                !string.Equals(sha, target.OriginalSha256, StringComparison.Ordinal))
                throw new InvalidDataException(
                    "FINESSE_ORIGINAL_GRAPHICS_14_MEMBER_MISMATCH: " + target.Relative);
    }
}
