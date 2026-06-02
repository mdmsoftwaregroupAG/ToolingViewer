using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MdmTooling.Data.Entities;

[Table("ToolComps")]
public class ToolComp
{
    public int GroupId { get; set; }
    public int SubGroup { get; set; }
    public int Status { get; set; }
    public int Manuf_Code { get; set; }
    [MaxLength(32)] public string Manufact_ID { get; set; } = "";

    public float? Val1  { get; set; } public float? Val2  { get; set; } public float? Val3  { get; set; }
    public float? Val4  { get; set; } public float? Val5  { get; set; } public float? Val6  { get; set; }
    public float? Val7  { get; set; } public float? Val8  { get; set; } public float? Val9  { get; set; }
    public float? Val10 { get; set; } public float? Val11 { get; set; } public float? Val12 { get; set; }
    public float? Val13 { get; set; } public float? Val14 { get; set; } public float? Val15 { get; set; }
    public float? Val16 { get; set; } public float? Val17 { get; set; } public float? Val18 { get; set; }
    public float? Val19 { get; set; } public float? Val20 { get; set; } public float? Val21 { get; set; }
    public float? Val22 { get; set; } public float? Val23 { get; set; } public float? Val24 { get; set; }
    public float? Val25 { get; set; }

    [MaxLength(48)] public string? Description { get; set; }
    [MaxLength(32)] public string? Design { get; set; }
    [MaxLength(12)] public string? KeyWord { get; set; }
    /// User1..User4 sind freie Felder; in MDM-Praxis: User1=ERP-Nr,
    /// User4=Artikelnummer beim Hersteller. Alles nchar — IMMER trimmen.
    [MaxLength(24)] public string? User1 { get; set; }
    [MaxLength(24)] public string? User2 { get; set; }
    [MaxLength(24)] public string? User3 { get; set; }
    [MaxLength(32)] public string? User4 { get; set; }
    /// FK auf ToolMaterial.IdentNo (Werkstoff/Schneidstoff).
    public int?    CutMaterial { get; set; }
    /// FK auf ToolCoolant.CoolId.
    public short?  Coolant { get; set; }
    /// 0 = Rechts (CW), 1 = Links (CCW). NULL = nicht gepflegt.
    public short?  Direction { get; set; }
    public float? Weight { get; set; }
    [MaxLength(24)] public string? ClampMe { get; set; }
    [MaxLength(24)] public string? ClampNext { get; set; }
    public DateTime? DateCreate { get; set; }
    public DateTime? DateModify { get; set; }
    public string? Remark { get; set; }

    public float? GetVal(int index) => index switch
    {
        1 => Val1, 2 => Val2, 3 => Val3, 4 => Val4, 5 => Val5,
        6 => Val6, 7 => Val7, 8 => Val8, 9 => Val9, 10 => Val10,
        11 => Val11, 12 => Val12, 13 => Val13, 14 => Val14, 15 => Val15,
        16 => Val16, 17 => Val17, 18 => Val18, 19 => Val19, 20 => Val20,
        21 => Val21, 22 => Val22, 23 => Val23, 24 => Val24, 25 => Val25,
        _ => null,
    };

    public void SetVal(int index, float? value)
    {
        switch (index)
        {
            case 1:  Val1  = value; break; case 2:  Val2  = value; break; case 3:  Val3  = value; break;
            case 4:  Val4  = value; break; case 5:  Val5  = value; break; case 6:  Val6  = value; break;
            case 7:  Val7  = value; break; case 8:  Val8  = value; break; case 9:  Val9  = value; break;
            case 10: Val10 = value; break; case 11: Val11 = value; break; case 12: Val12 = value; break;
            case 13: Val13 = value; break; case 14: Val14 = value; break; case 15: Val15 = value; break;
            case 16: Val16 = value; break; case 17: Val17 = value; break; case 18: Val18 = value; break;
            case 19: Val19 = value; break; case 20: Val20 = value; break; case 21: Val21 = value; break;
            case 22: Val22 = value; break; case 23: Val23 = value; break; case 24: Val24 = value; break;
            case 25: Val25 = value; break;
        }
    }
}
