using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    static class Aster
    {
        const int dark = 0x291830, gold = 0xf6c575, bright = 0xfff4c3, crimson = 0xac2845, red = 0xdf4541;
        const int indigo = 0x312d57, azure = 0x3f5f8d, steel = 0x7192b9, silver = 0xe3dcbf, tide = 0x14818b;
        public static void knight(Sheet z, float t, float decline)
        {
            z.glow(137, 289, 86, 13, 0x2f1f44, .76f); z.oval(139, 287, 58, 6, dark, .38f);
            float bob = Sin(t * 3) * 1.5f;
            // A wounded traveler sits up against his planted sword.
            z.pose(136, 288);
            z.fill(dark, -8, -82, -30, -65, -56, -15, -83, -7, -75, -2, 9, -4, 12, -42);
            z.fill(azure, -9, -79, -34, -55, -53, -13, -77, -6, -50, -6, 2, -14);
            z.fill(indigo, -18, -56, -29, -31, -66, -5, -11, -5, 6, -46);
            z.line(-61, -9, -21, -47, 2, gold); z.line(-47, -8, -17, -41, 2, steel);
            z.fill(dark, 2, -30, 33, -42, 52, -12, 66, -5, 63, 0, 40, -1, 31, -18, 8, -5);
            z.line(4, -19, 32, -34, 16, indigo); z.line(33, -36, 46, -7, 13, steel);
            z.line(38, -29, 48, -9, 6, silver); z.oval(32, -36, 10, 8, dark); z.oval(33, -37, 8, 6, steel); z.line(28, -41, 37, -39, 3, bright);
            z.fill(indigo, 42, -12, 52, -10, 63, -4, 63, -2, 43, -3); z.line(44, -12, 52, -12, 2, gold);
            z.fill(dark, -17, -24, 13, -18, 31, -11, 38, -4, 32, 1, -13, 0, -31, -7);
            z.fill(azure, -17, -18, 13, -15, 32, -4, 16, -3, -11, -6); z.line(9, -14, 12, -4, 4, gold);
            z.pose(136, 288 + bob, 1, 1, 2 * decline);
            z.fill(dark, -25, -66, 7, -77, 27, -62, 12, -20, -19, -15, -33, -36);
            z.fill(steel, -24, -55, 7, -70, 24, -60, 9, -29, -15, -24);
            z.fill(silver, 12, -67, 23, -60, 14, -40, 8, -47); z.fill(azure, -22, -57, 7, -62, 3, -36, -15, -27);
            z.line(-11, -38, 15, -40, 5, indigo); z.line(-12, -31, 14, -33, 3, gold);
            z.fill(dark, -22, -79, 15, -81, 30, -66, -11, -56, -33, -66); z.fill(azure, -19, -76, 16, -77, 28, -68, -12, -59, -28, -66);
            z.line(-24, -68, -4, -63, 2, 0x80b2e0); z.jewel(10, -66, 5, gold);
            z.oval(-14, -56, 18, 13, dark); z.oval(-14, -58, 15, 10, steel); z.oval(-14, -61, 11, 7, silver);
            z.arc(-13, -59, 15, 8, 15, 160, 3, gold);
            float a = Sin(t * 3);
            z.fill(dark, -6, -100, -17, -123, -37, -130, -54, -120, -60, -100, -43, -110, -22, -109);
            z.fill(crimson, -9, -101, -19, -121, -37, -127, -51, -118, -57, -106, -41, -114, -24, -112);
            z.fill(red, -18, -119, -34, -126, -50, -115 + 3 * a, -32, -120);
            z.oval(0, -91, 24, 24, dark); z.oval(1, -91, 21, 21, steel); z.oval(5, -95, 16, 16, silver);
            z.fill(azure, -19, -100, -9, -95, -6, -74, -19, -83);
            z.fill(dark, -6, -93, 32, -97, 21, -84, 14, -71, -4, -73, -12, -86);
            z.fill(0x11142e, -6, -89, 27, -93, 14, -78, -3, -80);
            z.line(-8, -95, 30, -98, 4, gold); z.line(-6, -96, 15, -98, 1, bright);
            z.fill(steel, 0, -84, 15, -84, 23, -87, 18, -73, 4, -76);
            z.fill(silver, 15, -84, 22, -86, 17, -74); z.line(4, -82, 5, -77, 2, dark); z.line(9, -82, 10, -77, 2, dark);
            z.circle(-8, -90, 5, dark); z.circle(-8, -90, 3, gold);
            z.line(4, -109, 18, -99, 4, bright); z.line(-8, -109, -2, -94, 3, azure);
            z.pose(136, 288);
            z.fill(dark, 53, -58, 64, -58, 60, 2, 55, 2); z.fill(steel, 55, -57, 62, -57, 58, 0); z.line(61, -55, 58, -3, 2, bright);
            z.line(58, -54, 58, -90, 7, dark); z.line(58, -56, 58, -87, 3, 0xa05b38); z.line(43, -57, 73, -57, 7, dark);
            z.line(43, -57, 73, -57, 3, gold); z.jewel(58, -90, 5, gold); z.jewel(58, -56, 6, gold); z.jewel(58, -56, 3, crimson);
            z.line(16, -58, 35, -47, 15, dark); z.line(21, -59, 35, -47, 11, azure);
            float fx = 57 - 8 * decline, fy = -69 - 20 * decline;
            z.line(35, -47, fx, fy, 13, dark); z.line(35, -47, fx, fy, 9, steel); z.line(39, -51, fx, fy, 4, silver);
            z.circle(fx, fy, 7, dark); z.circle(fx, fy, 5, 0x925736);
            for (int j = 0; j < 4; j++) z.line(fx - 4 + 3 * j, fy, fx - 5 + 3 * j, fy - 3 - decline * (j == 0 ? 8 : 12 - j), 2.6f, 0xc58c57);
            // A heraldic shield resting against the left shin.
            z.pose(102, 259, 1, 1, -13);
            z.fill(dark, -25, -24, -3, -33, 23, -23, 22, 9, 13, 23, -2, 32, -20, 19, -25, -5);
            z.fill(gold, -22, -22, -3, -30, 20, -21, 19, 8, 11, 21, -2, 29, -17, 17, -22, -5);
            z.fill(indigo, -19, -19, -3, -27, 17, -19, 16, 7, 8, 19, -2, 25, -15, 16, -19, -4);
            z.fill(azure, -17, -17, -3, -24, -2, 22, -13, 15, -17, -4);
            z.jewel(-1, -1, 13, gold); z.jewel(-1, -1, 9, indigo); z.jewel(-1, -1, 5, bright);
            z.line(-1, -19, -1, 17, 1.5f, gold);
            z.pose();
        }
        public static void supplyChest(Sheet z, float open)
        {
            z.glow(535, 288, 66, 15, dark, .85f);
            z.pose(535, 285);
            z.pill(-36, -34 - 25 * open, 72, 33, 9, dark);
            z.pill(-33, -31 - 25 * open, 66, 26, 8, 0x814130);
            z.pill(-30, -29 - 25 * open, 60, 25, 7, 0xbc6c37);
            for (int j = -1; j <= 1; j += 2) z.rect(j * 23 - 3, -31 - 25 * open, 6, 29, gold);
            z.pill(-31, -28 - 25 * open, 62, open * 25, 4, dark);
            z.glow(0, -30, 64, 44, 0xffd562, .84f * open);
            z.rect(-37, -30, 74, 31, dark); z.rect(-34, -27, 68, 25, 0x7a3732);
            z.rect(-34, -27, 68, 4, gold); z.rect(-34, -23, 68, 3, 0xc46a33);
            z.rect(-34, -6, 68, 4, 0xa75330);
            for (int j = -1; j <= 1; j += 2)
            {
                z.rect(j * 23 - 3, -28, 6, 25, 0xdf9948); z.rect(j * 23 - 2, -28, 2, 25, bright);
                z.jewel(j * 28, -7, 3, gold);
            }
            z.jewel(0, -23, 10, dark); z.jewel(0, -23, 8, gold); z.jewel(0, -23, 4, 0x4e2531);
            z.pose();
        }
        public static void potion(Sheet z, float x, float y, float t)
        {
            z.glow(x, y, 34, 34, 0xffdfa6, .75f); z.oval(x, y, 13, 14, dark);
            z.oval(x, y, 11, 12, 0xb9f3ff); z.oval(x, y + 2, 10, 9, 0xaa214d); z.oval(x + 1, y + 1, 8, 8, 0xf13b58);
            z.oval(x, y - 2, 9, 3, 0xff8c90); z.circle(x - 5, y - 5, 3, 0xffffff);
            z.pill(x - 6, y - 21, 12, 13, 2, dark); z.rect(x - 4, y - 18, 8, 8, 0xd39448); z.rect(x - 5, y - 14, 10, 3, bright);
            z.spark(x + 8, y + 3, 4 + 2 * Sin(t * 6), bright);
        }
    }
}
