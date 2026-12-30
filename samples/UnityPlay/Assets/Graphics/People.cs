using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Npc.Unity;
using Npc.Engine;
using Newtonsoft.Json;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;
using Q = UnityEngine.Quaternion;
using U = UnityEngine.Object;
using Rng = UnityEngine.Random;

public partial class Demo
{
    class Doll
    {
        public T root, body, head, oval, mark;
        public T[] upper = new T[2], fore = new T[2], hand = new T[2], shoe = new T[2], leg = new T[2], eye = new T[2];
        public float look, lean, roll, baseSize;
        public bool dash;
        public void palm(int j, V target)
        {
            int s = 2 * j - 1;
            V a = v(s * .285f, .91f, -.005f);
            V b = V.Lerp(a, target, .54f) + v(s * .062f, -.09f, .072f);
            span(upper[j], a, b, .129f);
            span(fore[j], b, target, .096f);
            hand[j].localPosition = target;
        }
        public void pose(float t, V at, float yaw, float walk = 0, float crouch = 0, float jump = 0, float phase = 0)
        {
            float stride = Sin(t * 13 + phase);
            root.localPosition = at;
            root.localRotation = Q.Euler(0, yaw, 0);
            float bob = Abs(stride) * .085f * walk + .016f * Sin(t * 4 + phase);
            body.localPosition = up * (bob - crouch + jump);
            body.localRotation = Q.Euler(-6 * walk, 0, stride * walk * 4);
            head.localRotation = Q.Euler(look + 1.5f * Sin(t * 4 + phase), lean, roll + 1.4f * Sin(t * 3.6f + phase));
            for (int j = 0; j < 2; j++)
            {
                float s = 2 * j - 1;
                V ankle = v(.164f * s, .123f + jump + Max(0, Cos(t * 13 + phase) * s) * .16f * walk, -.035f + .335f * stride * s * walk);
                span(leg[j], ankle, v(.152f * s, .55f + bob - crouch + jump, 0), .119f);
                shoe[j].localPosition = ankle;
                rot(shoe[j], -walk * stride * s * 17, -s * 9);
                palm(j, v(.406f * s, .595f + walk * .116f, -.09f - .32f * walk * stride * s));
                bool blink = Repeat(t + phase, 3.45f) > 3.32f;
                eye[j].localScale = v(1, blink ? .16f : 1, 1);
            }
            if (mark) { mark.localPosition = v(0, mark.localPosition.y, 0); rot(mark, 0, t * 95); }
        }
    }
    Doll person(V p, float yaw, int shirt, int hair, int pants = 0x37304c, int skin = 0xffb386, int style = 0, float size = 1, bool main = false)
    {
        var d = new Doll(); d.root = group(scene, p, yaw, size); d.baseSize = size; d.body = group(d.root); d.head = group(d.body, v(0, 1.51f, 0));
        T g = d.body, h = d.head;
        d.oval = shadow(d.root, V.zero, 1.55f, 1.16f, .56f);
        if (main) { hoop(d.root, up * .026f, .566f, .022f, lit(0x85ffe2), 44); d.mark = pointer(d.root, 2.51f, 0x75ffe0); }
        for (int j = 0; j < 2; j++)
        {
            int s = 2 * j - 1;
            d.leg[j] = cyl(d.root, V.zero, .11f, 1, pants, 1.06f);
            T shoe = d.shoe[j] = group(d.root);
            box(shoe, v(0, -.067f, -.045f), v(.297f, .088f, .418f), 0xffedc9, .04f);
            box(shoe, v(0, .013f, -.045f), v(.292f, .192f, .41f), style == 4 ? shirt : 0x673949, .076f);
            box(shoe, v(0, .068f, -.17f), v(.176f, .068f, .052f), 0xf5c39b, .025f);
            d.upper[j] = cyl(g, V.zero, .14f, 1, shirt, 1.05f, 16);
            orb(g, v(s * .272f, .928f, 0), .278f, shirt);
            d.fore[j] = cyl(g, V.zero, .103f, 1, skin);
            d.hand[j] = group(g); orb(d.hand[j], V.zero, .232f, skin, 14);
            orb(d.hand[j], v(-s * .053f, .079f, -.054f), .108f, skin, 12);
        }
        ball(g, v(0, .511f, 0), v(.65f, .317f, .51f), pants);
        cyl(g, v(0, .765f, 0), .375f, .526f, shirt, .794f);
        cyl(g, v(0, .535f, 0), .373f, .075f, style == 4 ? 0xf9fcf1 : 0x433049, .99f);
        ball(g, v(0, .966f, 0), v(.616f, .27f, .601f), shirt);
        cyl(g, v(0, 1.066f, 0), .225f, .145f, 0xffedcb, 1.09f);
        ball(h, V.zero, v(1.029f, .94f, .916f), skin, 26);
        ball(h, v(0, .092f, .133f), v(1.121f, 1.044f, .965f), hair, 24);
        int ink = 0x331f39;
        for (int j = 0; j < 2; j++)
        {
            int s = 2 * j - 1;
            ball(h, v(s * .473f, -.079f, -.03f), v(.223f, .26f, .207f), skin);
            ball(h, v(s * .511f, -.092f, -.117f), v(.105f, .119f, .036f), 0xdc765b);
            T e = d.eye[j] = group(h, v(s * .2f, -.063f, -.417f), -22 * s);
            ball(e, V.zero, v(.112f, .169f, .067f), ink, 16);
            orb(e, v(-.016f, .028f, -.033f), .035f, lit(0xfff5cd), 10);
            rot(ball(h, v(s * .202f, .066f, -.413f), v(.141f, .033f, .036f), hair), 0, -s * 26, 7 * s);
            rot(ball(h, v(s * .296f, -.156f, -.344f), v(.136f, .067f, .038f), skin == 0xffb386 ? 0xff806e : 0xd97668), 0, -s * 35);
            rot(ball(h, v(s * .429f, .173f, -.134f), v(.256f, .504f, .412f), hair), 0, s * 18, s * 11);
            if (style == 0 || style == 1 || style == 3 || style == 6)
            {
                ball(h, v(s * .417f, -.058f, .19f), v(.383f, .695f, .584f), hair);
                if (style == 1) for (int k = 0; k < 4; k++) orb(h, v(s * (.47f - k * .015f), -.24f - .117f * k, .068f), .24f - k * .021f, k == 3 ? shirt : hair, 14);
            }
        }
        orb(h, v(0, -.137f, -.439f), .075f, skin, 12);
        for (int s = -1; s <= 1; s += 2) rot(ball(h, v(.034f * s, -.228f, -.396f), v(.091f, .029f, .039f), ink, 12), 0, 0, s * 24);
        for (int k = 0; k < 5; k++)
        {
            float a = (k - 2) * .176f;
            rot(ball(h, v(a, .30f - Abs(a) * .09f, -.344f + a * a * .82f), v(.33f, .39f - (k % 3 == 1 ? .078f : 0), .30f), hair), 4, -a * 75, k % 2 == 0 ? 24 : -28);
        }
        if (style == 0 || style == 1)
        {
            T apron = group(g);
            box(apron, v(0, .792f, -.336f), v(.44f, .51f, .09f), style == 0 ? 0x24585c : 0x385485, .04f);
            for (int s = -1; s <= 1; s += 2)
            {
                rot(box(apron, v(s * .177f, .994f, -.295f), v(.075f, .251f, .072f), 0xfcc674), -23, 0, -s * 6);
                orb(apron, v(s * .162f, .931f, -.388f), .056f, 0xffda72);
            }
            box(apron, v(0, .665f, -.398f), v(.27f, .153f, .028f), 0xe69f62);
            box(apron, v(0, .695f, -.416f), v(.227f, .026f, .015f), 0xffe5a4);
        }
        if (style == 0)
        {
            T cap = rot(group(h, v(.012f, .422f, .004f)), 8, 0, -8);
            ball(cap, V.zero, v(1.19f, .474f, 1.074f), 0xd55646, 26);
            cyl(cap, v(0, -.101f, 0), .51f, .10f, 0x9e393a);
            orb(cap, v(0, .248f, 0), .123f, 0x923644);
            rot(cyl(cap, v(.225f, 0, -.501f), .105f, .048f, 0xffdd7d), 87, -23);
            ball(cap, v(.222f, 0, -.536f), v(.071f, .112f, .033f), 0x88382c);
        }
        if (style == 1)
        {
            T hat = rot(group(h, v(0, .351f, 0)), 9, 0, -4);
            cyl(hat, V.zero, .816f, .068f, 0xffda79, .985f, 32);
            hoop(hat, V.zero, .801f, .036f, 0xd58247);
            cyl(hat, up * .132f, .534f, .285f, 0xf6ba51, .846f);
            ball(hat, up * .259f, v(.913f, .19f, .901f), 0xffd46b);
            cyl(hat, up * .104f, .538f, .124f, 0xf35c50, .945f);
            for (int j = 0; j < 5; j++) orb(hat, v(.34f + Cos(j * 1.257f) * .085f, .131f + Sin(j * 1.257f) * .082f, -.428f), .141f, 0xfff7de);
            orb(hat, v(.35f, .135f, -.496f), .133f, 0xffab32);
        }
        if (style == 4)
        {
            cyl(h, v(0, .238f, 0), .572f, .131f, shirt, .973f, 32);
            hoop(h, v(0, .279f, 0), .569f, .017f, 0xffffea);
            for (int i = -1; i <= 1; i += 2) rot(box(g, v(i * .25f, .827f, -.221f), v(.053f, .449f, .062f), 0xfff6cd), -4, 0, i * 5);
        }
        if (style == 5 || style == 6)
        {
            T cap = rot(group(h, v(0, .324f, 0)), 8, 0, -3);
            ball(cap, up * .08f, v(1.11f, .63f, 1.04f), shirt);
            cyl(cap, V.zero, .575f, .163f, shirt, .993f, 32);
            hoop(cap, up * .069f, .561f, .022f, 0xffd276);
            if (style == 6) orb(cap, up * .418f, .25f, 0xfbd490);
            box(cap, v(0, .014f, -.577f), v(.255f, .151f, .038f), 0xf7e5a6);
        }
        d.look = 10; d.pose(0, p, yaw); return d;
    }
}
