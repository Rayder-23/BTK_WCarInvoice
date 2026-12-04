using System.Text;
using MsgKit;
using MsgKit.Enums;

var repoRoot = FindRepoRoot();
var emailsDir = Path.Combine(repoRoot, "Samples", "Emails");
Directory.CreateDirectory(emailsDir);

const string subject = "Stock offer VR2E26-123481 / Honda Vezel Hybrid — C&F Karachi";
const string fromName = "MDK Export Desk";
const string fromEmail = "tokyo@mdk-export.example";
const string toName = "CarInvoice Desk";
const string toEmail = "desk@carinvoice.local";

var body = """
Dear Desk,

Please prepare export invoice for the following unit.

Stock No: VR2-481
Chassis No: VR2E26-123481
Make: HONDA
Model: VEZEL HYBRID Z
Year: 2018
Mileage: 48,250 km
Color: WHITE PEARL
Engine CC: 1496
Engine No: LEB-5123481
Fuel: HYBRID
Transmission: CVT
Body: SUV
Doors: 5
Seats: 5
Condition: USED
Steering: RHD
Unladen Weight: 1380 kg
Auction Grade: 4.5

Buyer: AL NOOR TRADING LLC
Buyer Address: Plot 12, Industrial Area, Karachi
Consignee: AL NOOR TRADING LLC
Consignee Address: Plot 12, Industrial Area, Karachi
Port: KARACHI
Country: PAKISTAN

C&F: 6,850
Currency note: USD

Remarks / JP: 修復歴なし / 評価点 4.5

Regards,
MDK Export Desk
tokyo@mdk-export.example
""".Replace("\r\n", "\n").Replace("\n", "\r\n");

var emlPath = Path.Combine(emailsDir, "VR2E26-123481-STOCK-OFFER.eml");
var msgPath = Path.Combine(emailsDir, "VR2E26-123481-STOCK-OFFER.msg");
var txtPath = Path.Combine(emailsDir, "VR2E26-123481-STOCK-OFFER.txt");

File.WriteAllText(txtPath, body.TrimStart(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
WriteEml(emlPath, subject, fromName, fromEmail, toName, toEmail, body);
WriteMsg(msgPath, subject, fromName, fromEmail, toName, toEmail, body);

Console.WriteLine($"Wrote:\n  {emlPath}\n  {msgPath}\n  {txtPath}");

static void WriteEml(
    string path,
    string subject,
    string fromName,
    string fromEmail,
    string toName,
    string toEmail,
    string body)
{
    var now = DateTime.UtcNow.ToString("r");
    var sb = new StringBuilder();
    sb.Append("From: ").Append(fromName).Append(" <").Append(fromEmail).Append(">\r\n");
    sb.Append("To: ").Append(toName).Append(" <").Append(toEmail).Append(">\r\n");
    sb.Append("Subject: ").Append(subject).Append("\r\n");
    sb.Append("Date: ").Append(now).Append("\r\n");
    sb.Append("MIME-Version: 1.0\r\n");
    sb.Append("Content-Type: text/plain; charset=utf-8\r\n");
    sb.Append("Content-Transfer-Encoding: 8bit\r\n");
    sb.Append("\r\n");
    sb.Append(body);
    if (!body.EndsWith("\r\n", StringComparison.Ordinal))
        sb.Append("\r\n");
    File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}

static void WriteMsg(
    string path,
    string subject,
    string fromName,
    string fromEmail,
    string toName,
    string toEmail,
    string body)
{
    using var email = new Email(
        new Sender(fromEmail, fromName),
        subject,
        draft: false);

    email.Recipients.AddTo(toEmail, toName);
    email.BodyText = body;
    email.SentOn = DateTime.UtcNow;
    email.Importance = MessageImportance.IMPORTANCE_NORMAL;
    email.Save(path);
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "CarInvoice.sln"))
            || Directory.Exists(Path.Combine(dir.FullName, "CarInvoice.Core")))
            return dir.FullName;
        dir = dir.Parent;
    }

    return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
