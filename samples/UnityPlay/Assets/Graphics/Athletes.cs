using System;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    sealed class Athlete
    {
        public T root, torso, head;
        public T[] arm = new T[2], elbow = new T[2], forearm = new T[2], palm = new T[2], band = new T[2];
        public T[] shoe = new T[2], knee = new T[2], thigh = new T[2], shorts = new T[2], trim = new T[2], calf = new T[2], sock = new T[2];
        static V joint(V a, V b, float len, V direction)
        {
            V mid = (a + b) * .5f, side = V.ProjectOnPlane(direction, b - a).normalized;
            return mid + side * Sqrt(Max(.009f, len * len - (a - b).sqrMagnitude * .25f));
        }
        public void grab(int j, V world)
        {
            float side = j == 1 ? 1 : -1;
            var to = root.InverseTransformPoint(world);
            var from = root.InverseTransformPoint(torso.TransformPoint(v(.31f * side, .665f, -.022f)));
            V between = joint(from, to, .441f, v(side * .8f, -1, .546f));
            span(arm[j], from, between, .121f);
            elbow[j].localPosition = between;
            span(forearm[j], between, to, .102f);
            span(band[j], V.Lerp(between, to, .63f), V.Lerp(between, to, .84f), .088f);
            palm[j].localPosition = to;
            palm[j].localRotation = Quaternion.FromToRotation(up, to - between);
        }
        public void pose(float t, V pos, float heading, float walk, float crouch, float jump, float tilt, float stance, float face)
        {
            root.localPosition = pos; rot(root, 0, heading);
            float cycle = Sin(13 * t), bob = Abs(cycle) * walk * .075f + Sin(5 * t) * .018f;
            float hh = 1.335f - crouch + bob + jump;
            torso.localPosition = v(0, hh, 0);
            rot(torso, -tilt, 0, walk * cycle * 4);
            rot(head, tilt * .68f + face * .6f, face);
            for (int j = 0; j < 2; j++)
            {
                float side = j * 2 - 1, sw = side * cycle * walk;
                V foot = v(side * (.233f + stance), .098f + jump + Max(0, side * Cos(t * 13)) * walk * .254f, sw * .418f - .12f * side);
                V hip = v(side * .175f, hh, 0);
                V bend = joint(hip, foot, .637f, v(side * .37f, 0, -1));
                shoe[j].localPosition = foot; rot(shoe[j], 13 * sw, -side * 14);
                knee[j].localPosition = bend;
                span(thigh[j], hip, bend, .187f); span(calf[j], bend, foot, .131f);
                span(shorts[j], hip + up * .154f, V.Lerp(hip, bend, .71f), .202f);
                span(trim[j], V.Lerp(hip, bend, .58f), V.Lerp(hip, bend, .664f), .226f);
                span(sock[j], V.Lerp(bend, foot, .48f), foot, .116f);
                grab(j, root.TransformPoint(v(.445f * side, hh - .115f, -.33f + .443f * sw)));
            }
        }
    }
    Athlete athlete(int number, int uniform, int color, int skin, int hair)
    {
        var p = new Athlete();
        var g = p.root = group(scene); var waist = p.torso = group(g);
        var head = p.head = group(waist, v(0, 1.071f, -.045f));
        bool defending = number == 2;
        // Faceted jerseys and shoes, with articulated knees, wrists and ankles.
        shadow(g, V.zero, 1.53f, 1.12f, .64f);
        T part(T parent, V loc, float rx, float h, float rz, int c, float end, int n = 10)
        {
            var t = cyl(parent, loc, rx, h, c, end, n, true);
            t.localScale = v(rx, h, rz); return t;
        }
        part(waist, up * .044f, .339f, .279f, .212f, uniform, .85f);
        part(waist, up * .12f, .301f, .064f, .213f, color, 1);
        part(waist, v(0, .412f, 0), .284f, .627f, .207f, uniform, 1.224f);
        part(waist, v(0, .753f, 0), .347f, .112f, .222f, uniform, .579f);
        part(waist, v(0, .82f, 0), .149f, .24f, .132f, skin, .86f);
        part(waist, v(0, .796f, 0), .179f, .045f, .166f, color, .868f);
        var nr = label(waist, v(0, .427f, -.253f), number.ToString(), .408f, lit(0xffffff)); nr.fontStyle = FontStyle.BoldAndItalic;
        rot(nr.transform, -6); rot(label(waist, v(0, .435f, .26f), number.ToString(), .44f, lit(0xffffff)).transform, -6, 180);
        for (int j = 0; j < 2; j++)
        {
            int side = j * 2 - 1;
            rod(waist, v(side * .263f, .142f, -.078f), v(side * .321f, .619f, -.112f), .037f, color);
            ball(waist, v(side * .311f, .66f, -.01f), v(.257f, .292f, .328f), skin, 10, true);
            rod(waist, v(side * .14f, .767f, -.172f), v(0, .682f, -.251f), .026f, color);
            ball(head, v(.178f * side, -.017f, 0), v(.066f, .116f, .074f), skin, 8, true);
            box(head, v(.072f * side, .01f, -.18f), v(.053f, .036f, .033f), 0x2d1d2a, .005f);
            rot(box(head, v(.079f * side, .063f, -.164f), v(.102f, .026f, .042f), hair, .002f), 0, side * -8, side * 8);
            p.arm[j] = cyl(g, V.zero, 1, 1, skin, .858f, 9, true);
            p.elbow[j] = ball(g, V.zero, v(.202f, .19f, .19f), skin, 8, true);
            p.forearm[j] = cyl(g, V.zero, 1, 1, skin, .691f, 9, true);
            p.band[j] = cyl(g, V.zero, 1, 1, j == 0 ? color : 0xf6faff, .93f, 10, true);
            p.palm[j] = group(g);
            ball(p.palm[j], v(0, .034f, 0), v(.143f, .22f, .177f), skin, 9, true);
            for (int i = -1; i < 3; i++) box(p.palm[j], v(-.018f, .119f, .036f * i - .02f), v(.054f, .126f - .023f * Abs(i), .035f), skin, .012f);
            ball(p.palm[j], v(-side * .067f, .057f, -.068f), v(.072f, .119f, .082f), skin, 8, true);
            p.thigh[j] = cyl(g, V.zero, 1, 1, skin, .703f, 10, true);
            p.knee[j] = ball(g, V.zero, v(.275f, .27f, .267f), skin, 10, true);
            p.calf[j] = cyl(g, V.zero, 1, 1, skin, .68f, 10, true);
            p.sock[j] = cyl(g, V.zero, 1, 1, defending ? 0x29253a : 0xf4f6f3, .81f, 10, true);
            p.shorts[j] = cyl(g, V.zero, 1, 1, uniform, 1.108f, 10, true);
            p.trim[j] = cyl(g, V.zero, 1, 1, color, 1.014f, 10, true);
            T foot = p.shoe[j] = group(g);
            box(foot, v(0, -.058f, -.085f), v(.276f, .076f, .529f), 0xf5fafc, .031f);
            box(foot, v(0, .010f, -.089f), v(.266f, .134f, .504f), defending ? 0xfe5837 : 0xffc32c, .05f);
            rot(box(foot, v(0, .078f, -.008f), v(.268f, .143f, .314f), uniform, .04f), -14);
            for (int k = 0; k < 3; k++) rot(box(foot, v(0, .075f + k * .029f, -.24f + k * .056f), v(.18f, .034f, .044f), 0xffffff, .01f), -15);
        }
        ball(head, V.zero, v(.392f, .48f, .391f), skin, 12, true);
        part(head, v(0, -.095f, -.035f), .137f, .203f, .134f, skin, 1.25f);
        ball(head, v(0, -.045f, -.186f), v(.076f, .094f, .081f), skin, 8, true);
        box(head, v(0, -.12f, -.17f), v(.099f, .022f, .027f), 0x6a302c, .006f);
        ball(head, v(0, .133f, .009f), v(.41f, .258f, .428f), hair, 12, true);
        ball(head, v(0, .021f, .115f), v(.353f, .322f, .21f), hair, 10, true);
        if (number == 7)
        {
            for (int j = 0; j < 8; j++) ball(head, v(.14f * Cos(j * PI / 4), .207f, .143f * Sin(j * PI / 4)), v(.218f, .212f, .217f), hair, 9, true);
            part(head, v(0, .123f, 0), .218f, .074f, .214f, color, 1, 16);
        }
        else if (defending)
        {
            part(head, v(0, .147f, 0), .204f, .143f, .196f, hair, .93f);
            ball(head, v(0, -.137f, -.007f), v(.299f, .19f, .318f), hair, 10, true);
        }
        else
        {
            for (int i = -2; i <= 2; i++)
                rot(ball(head, v(i * .077f, .219f, .026f), v(.116f, .196f, .451f), hair, 10, true), 0, 0, -21);
        }
        return p;
    }
}
