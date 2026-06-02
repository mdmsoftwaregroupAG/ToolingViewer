using System.IO;
using System.Text;
using System.Xml.Linq;

namespace MdmTooling.Core.Config;

/// Liest <c>MdmConfig.xml</c> (im NET_PATH abgelegt) und baut daraus eine
/// SQL-Server-Connection-String. Format des XML entspricht der Delphi-
/// MainDataModule.GetConfigStr-Konvention:
///
/// <code>
/// &lt;MDM_Config&gt;
///   &lt;SQL_Connection&gt;
///     &lt;ServerInstance&gt;...&lt;/ServerInstance&gt;
///     &lt;DataBaseName&gt;...&lt;/DataBaseName&gt;
///     &lt;Authentication&gt;SQL_AUTHORITY&lt;/Authentication&gt;
///     &lt;UserName&gt;...&lt;/UserName&gt;
///     &lt;Password&gt;XOR-encoded&lt;/Password&gt;
///   &lt;/SQL_Connection&gt;
/// &lt;/MDM_Config&gt;
/// </code>
///
/// Das Passwort ist mit dem MdmManager-XOR-Cipher (XOR 0x99FF pro UTF-16-Char)
/// verschluesselt — MainDataModule.pas:6715. Symmetrisch, gleiche Operation
/// fuer Encrypt + Decrypt.
///
/// Liegt in MdmTooling.Core (statt im Viewer), damit Viewer UND CLI dieselbe
/// Connection-String-Auflösung nutzen — eine Quelle, keine Duplizierung.
public static class MdmConfigReader
{
    public static string BuildConnectionString(string mdmConfigXmlPath)
    {
        if (!File.Exists(mdmConfigXmlPath))
            throw new FileNotFoundException("MdmConfig.xml nicht gefunden", mdmConfigXmlPath);

        var doc = XDocument.Load(mdmConfigXmlPath);
        var sql = doc.Root?.Element("SQL_Connection")
            ?? throw new InvalidOperationException(
                $"MdmConfig.xml: <SQL_Connection> fehlt in {mdmConfigXmlPath}");

        var server   = (string?)sql.Element("ServerInstance") ?? "";
        var database = (string?)sql.Element("DataBaseName")   ?? "";
        var auth     = (string?)sql.Element("Authentication") ?? "";
        var user     = (string?)sql.Element("UserName")       ?? "";
        var encPwd   = (string?)sql.Element("Password")       ?? "";

        var sb = new StringBuilder();
        Append(sb, "Server",   server);
        Append(sb, "Database", database);

        // Trust + plain Encrypt=False fuer interne MDM-SQL-Server, die haeufig
        // self-signed Zertifikate haben oder ueberhaupt kein TLS aushandeln.
        // Microsoft.Data.SqlClient ab 4.0 verschluesselt sonst by-default und
        // schlaegt mit "Cannot trust certificate" fehl.
        sb.Append("TrustServerCertificate=True;");
        sb.Append("Encrypt=False;");

        if (string.Equals(auth, "SQL_AUTHORITY", StringComparison.OrdinalIgnoreCase))
        {
            Append(sb, "User Id",  user);
            Append(sb, "Password", XorDecrypt(encPwd));
        }
        else
        {
            sb.Append("Integrated Security=True;");
        }

        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string key, string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        // Connection-String-Werte mit ; oder ' muessen in '...' gewrappt
        // werden — bei interner MDM-SQL kein Realfall, aber sauber einbauen.
        if (value.Contains(';') || value.Contains('\''))
            value = "'" + value.Replace("'", "''") + "'";
        sb.Append(key).Append('=').Append(value).Append(';');
    }

    /// XOR-Cipher 0x99FF pro UTF-16-Char. Identisch mit der Delphi-Routine in
    /// MainDataModule.pas:6713-6716 und 6730-6733. Symmetrisch.
    public static string XorDecrypt(string encrypted)
    {
        if (string.IsNullOrEmpty(encrypted)) return "";
        var sb = new StringBuilder(encrypted.Length);
        foreach (var c in encrypted)
            sb.Append((char)(c ^ 0x99FF));
        return sb.ToString();
    }
}
