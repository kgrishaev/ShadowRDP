using System;
using System.Collections.Generic;

class TestRunner
{
    [STAThread]
    static int Main()
    {
        return MainForm.RunAllTests();
    }
}

partial class MainForm
{
    static int testsPassed;
    static int testsFailed;

    static void Assert(bool cond, string name)
    {
        if (cond)
        {
            testsPassed++;
        }
        else
        {
            testsFailed++;
            Console.Error.WriteLine("FAIL: " + name);
        }
    }

    static void AssertEq(string expected, string actual, string name)
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            testsPassed++;
        }
        else
        {
            testsFailed++;
            Console.Error.WriteLine("FAIL: " + name + " | expected=<" + (expected ?? "null") + "> actual=<" + (actual ?? "null") + ">");
        }
    }

    public static int RunAllTests()
    {
        testsPassed = 0;
        testsFailed = 0;

        // IsValidHost
        Assert(IsValidHost("PC-01"), "IsValidHost simple");
        Assert(IsValidHost("192.168.1.10"), "IsValidHost IPv4");
        Assert(IsValidHost("pc_01.corp.local"), "IsValidHost FQDN");
        Assert(!IsValidHost(""), "IsValidHost empty");
        Assert(!IsValidHost("PC-01 & calc"), "IsValidHost injection");
        Assert(!IsValidHost("PC-01\" /s"), "IsValidHost quote");

        // SafeQuoteArg
        AssertEq("hello 'world'", SafeQuoteArg("hello \"world\"\\"), "SafeQuoteArg quotes and trailing slash");
        AssertEq("a  b c", SafeQuoteArg("a\r\nb\nc"), "SafeQuoteArg newlines");

        // Unc
        AssertEq(@"\\PC01\C$\Windows\Temp", Unc("PC01", @"C:\Windows\Temp\"), "Unc normal");
        AssertEq(@"\\PC01\D$\Data", Unc("PC01", @"D:\Data"), "Unc drive D");
        Assert(Unc("PC01", @"\\server\share") == null, "Unc rejects UNC");

        // Parse (query session EN + RU)
        string qSessEn =
            " SESSIONNAME       USERNAME                 ID  STATE   TYPE        DEVICE\r\n" +
            " services                                    0  Disc\r\n" +
            ">console           ivanov                    1  Active\r\n" +
            " rdp-tcp#0         petrov                    2  Active\r\n" +
            "                   sidorov                   3  Disc\r\n" +
            " rdp-tcp                                 65536  Listen\r\n";
        var sessions = Parse(qSessEn);
        Assert(sessions.Count == 3, "Parse EN count");
        AssertEq("1", sessions[0].Id, "Parse EN id0");
        AssertEq("ivanov", sessions[0].User, "Parse EN user0");
        AssertEq("console", sessions[0].Name, "Parse EN name0");
        AssertEq("petrov", sessions[1].User, "Parse EN user1");
        AssertEq("sidorov", sessions[2].User, "Parse EN user2");
        AssertEq("", sessions[2].Name, "Parse EN disconnected empty session name");

        string qSessRu =
            " СЕАНС             ПОЛЬЗОВАТЕЛЬ             ID  СТАТУС  ТИП\r\n" +
            ">console           admin                     1  Активно\r\n" +
            "Ошибка 5 при получении имен сеансов\r\n";
        var sessRu = Parse(qSessRu);
        Assert(sessRu.Count == 1, "Parse RU count");
        AssertEq("admin", sessRu[0].User, "Parse RU user");

        // ParseUsers & ParseIdle
        string qUser =
            " USERNAME              SESSIONNAME        ID  STATE   IDLE TIME  LOGON TIME\r\n" +
            ">ivanov                console             1  Active      none   29.12.2026 08:00\r\n" +
            " petrov                rdp-tcp#0           2  Active        15   29.12.2026 08:05\r\n" +
            " sidorov                                   3  Disc     2+03:40   27.12.2026 09:00\r\n";
        var users = ParseUsers(qUser);
        Assert(users.Count == 3, "ParseUsers count");
        var idle = ParseIdle(qUser);
        AssertEq("активен", idle["1"], "ParseIdle none");
        AssertEq("15 мин", idle["2"], "ParseIdle minutes");
        AssertEq("2 дн 3 ч", idle["3"], "ParseIdle days+hours");

        // FormatIdle
        AssertEq("активен", FormatIdle("."), "FormatIdle dot");
        AssertEq("активен", FormatIdle("0"), "FormatIdle zero");
        AssertEq("1 ч 5 мин", FormatIdle("1:05"), "FormatIdle h:mm");
        AssertEq("45 мин", FormatIdle("0:45"), "FormatIdle 0:mm");

        // FormatQueryError
        Assert(FormatQueryError("Error [5]: Access is denied.", 1).Contains("AllowRemoteRPC=1"), "FormatQueryError EN 5");
        Assert(FormatQueryError("Ошибка [1722] при подключении", 1).Contains("1722"), "FormatQueryError RU 1722");

        // ParseCsv
        var csv = ParseCsv("a,\"b,c\",\"d\"\"e\"\r\n1,2,3\n");
        Assert(csv.Count == 2, "ParseCsv rows");
        AssertEq("b,c", csv[0][1], "ParseCsv comma in quotes");
        AssertEq("d\"e", csv[0][2], "ParseCsv escaped quote");
        AssertEq("3", csv[1][2], "ParseCsv second row");

        // NormRepo
        AssertEq("kgrishaev/ShadowRDP", NormRepo("kgrishaev/ShadowRDP"), "NormRepo short");
        AssertEq("kgrishaev/ShadowRDP", NormRepo("https://github.com/kgrishaev/ShadowRDP.git"), "NormRepo url .git");
        AssertEq("kgrishaev/ShadowRDP", NormRepo("https://github.com/kgrishaev/ShadowRDP/releases"), "NormRepo url subpath");
        Assert(NormRepo("not a repo") == null, "NormRepo invalid");

        // BuildUninstallCommand
        var msiApp = new AppEntry { Uninstall = "MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB}" };
        AssertEq("MsiExec.exe /X {12345678-1234-1234-1234-1234567890AB} /qn /norestart",
            BuildUninstallCommand(msiApp, true), "BuildUninstallCommand MSI quiet");
        AssertEq("MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB}",
            BuildUninstallCommand(msiApp, false), "BuildUninstallCommand MSI interactive");
        var quietApp = new AppEntry { Uninstall = "uninst.exe", Quiet = "uninst.exe /S" };
        AssertEq("uninst.exe /S", BuildUninstallCommand(quietApp, true), "BuildUninstallCommand uses Quiet");

        // EscapeLdap, OuOf, CnOf
        AssertEq(@"a\5cb\2a\28c\29\00", EscapeLdap("a\\b*(c)\0"), "EscapeLdap special chars");
        AssertEq("IT, Moscow", OuOf(@"CN=PC01,OU=IT\, Moscow,DC=corp,DC=local"), "OuOf escaped comma");
        AssertEq("Computers", OuOf(@"CN=PC01,CN=Computers,DC=corp,DC=local"), "OuOf fallback");
        AssertEq("Domain Admins", CnOf(@"CN=Domain Admins,CN=Users,DC=corp,DC=local"), "CnOf group");

        Console.WriteLine("Tests passed: " + testsPassed + ", failed: " + testsFailed);
        return testsFailed == 0 ? 0 : 1;
    }
}
