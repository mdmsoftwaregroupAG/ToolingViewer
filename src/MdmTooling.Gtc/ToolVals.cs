using MdmTooling.Data.Entities;

namespace MdmTooling.Gtc;

/// Liest die 25 Val-Spalten (Val1..Val25) einer <see cref="ToolComp"/> ODER
/// <see cref="ToolAssembly"/> in ein <c>float?[25]</c>. Geteilt zwischen
/// Viewer-Live-Ansicht und GTC-Build, damit die Slot-Extraktion an genau einer
/// Stelle definiert ist — keine Duplizierung.
public static class ToolVals
{
    public static IReadOnlyList<float?> Extract(ToolComp? comp, ToolAssembly? asm)
    {
        var arr = new float?[25];
        if (comp != null)
        {
            arr[0]  = comp.Val1;  arr[1]  = comp.Val2;  arr[2]  = comp.Val3;  arr[3]  = comp.Val4;  arr[4]  = comp.Val5;
            arr[5]  = comp.Val6;  arr[6]  = comp.Val7;  arr[7]  = comp.Val8;  arr[8]  = comp.Val9;  arr[9]  = comp.Val10;
            arr[10] = comp.Val11; arr[11] = comp.Val12; arr[12] = comp.Val13; arr[13] = comp.Val14; arr[14] = comp.Val15;
            arr[15] = comp.Val16; arr[16] = comp.Val17; arr[17] = comp.Val18; arr[18] = comp.Val19; arr[19] = comp.Val20;
            arr[20] = comp.Val21; arr[21] = comp.Val22; arr[22] = comp.Val23; arr[23] = comp.Val24; arr[24] = comp.Val25;
        }
        else if (asm != null)
        {
            arr[0]  = asm.Val1;  arr[1]  = asm.Val2;  arr[2]  = asm.Val3;  arr[3]  = asm.Val4;  arr[4]  = asm.Val5;
            arr[5]  = asm.Val6;  arr[6]  = asm.Val7;  arr[7]  = asm.Val8;  arr[8]  = asm.Val9;  arr[9]  = asm.Val10;
            arr[10] = asm.Val11; arr[11] = asm.Val12; arr[12] = asm.Val13; arr[13] = asm.Val14; arr[14] = asm.Val15;
            arr[15] = asm.Val16; arr[16] = asm.Val17; arr[17] = asm.Val18; arr[18] = asm.Val19; arr[19] = asm.Val20;
            arr[20] = asm.Val21; arr[21] = asm.Val22; arr[22] = asm.Val23; arr[23] = asm.Val24; arr[24] = asm.Val25;
        }
        return arr;
    }
}
