using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    System.Action armoredVehicle(Unit u)
    {
        bool red = u.side == Side.Invader;
        int paint = red ? 0xca3025 : 0x126cce, trim = red ? 0xff6941 : 0x49c1ff;
        const int rubber = 0x19212b;
        var unit = group(scene);
        var hull = group(unit);
        var turret = group(unit, up * .49f);
        shadow(unit, V.zero, 2.17f, 1.47f, .69f);
        for (int s = -1; s <= 1; s += 2)
        {
            var track = group(hull, v(0, 0, s * .438f));
            box(track, up * .206f, v(1.58f, .39f, .268f), rubber, .112f);
            for (int k = -2; k <= 2; k++)
            {
                V at = v(k * .29f, .206f, s * .14f);
                rot(cyl(track, at, .124f, .036f, slate, 1, 9, true), 90);
                rot(cyl(track, at + v(0, 0, s * .024f), .057f, .035f, gunmetal, 1, 7), 90);
            }
            box(track, up * .401f, v(1.61f, .11f, .303f), paint, .045f);
            for (int j = 0; j < 3; j++) box(track, v(-.53f + j * .511f, .37f, s * .158f), v(.473f, .19f, .032f), paint, .012f);
            box(track, v(.70f, .354f), v(.194f, .138f, .267f), steel, .012f);
            box(track, v(.817f, .378f), v(.048f, .085f, .177f), lit(0xfff9cc), .013f);
            box(track, v(-.815f, .331f), v(.049f, .075f, .19f), lit(0xff4023), 0);
            box(track, v(.388f, .459f), v(.108f, .019f, .31f), ice, 0);
        }
        box(hull, up * .314f, v(1.68f, .34f, .784f), slate, .112f);
        box(hull, up * .453f, v(1.43f, .175f, .739f), paint, .069f);
        for (int i = 0; i < 4; i++) box(hull, v(-.752f + i * .085f, .54f), v(.056f, .048f, .643f), gunmetal, 0);
        rot(box(hull, v(.705f, .43f), v(.38f, .106f, .78f), paint, .019f), 0, 0, -22);
        cyl(turret, V.zero, .42f, .175f, rubber, 1, 10, true);
        box(turret, v(-.054f, .17f), v(1.01f, .32f, .784f), paint, .113f);
        box(turret, v(.137f, .27f), v(.585f, .14f, .712f), trim, .041f);
        cyl(turret, v(-.163f, .341f, -.043f), .214f, .071f, gunmetal, .90f, 10, true);
        cyl(turret, v(-.163f, .39f, -.043f), .151f, .046f, paint, 1, 10, true);
        box(turret, v(-.365f, .313f, .267f), v(.174f, .129f, .178f), steel, 0);
        box(turret, v(-.268f, .328f, .267f), v(.026f, .075f, .141f), lit(red ? 0xffc95a : 0x72feff), 0);
        for (int s = -1; s <= 1; s += 2)
        {
            box(turret, v(.064f, .187f, s * .39f), v(.209f, .18f, .032f), ice, 0);
            box(turret, v(.281f, .171f, s * .372f), v(.165f, .148f, .11f), gunmetal, 0);
        }
        rod(turret, v(-.45f, .239f, -.275f), v(-.52f, .75f, -.275f), .019f, gunmetal, .5f, 6);
        box(turret, v(.398f, .174f), v(.24f, .227f, .304f), gunmetal);
        var barrel = group(turret, v(.45f, .17f));
        rod(barrel, V.zero, right, .081f, gunmetal, .74f, 9);
        rod(barrel, V.zero, right * .30f, .107f, steel, 1, 9);
        box(barrel, right * .95f, v(.238f, .166f, .177f), rubber, .03f);
        box(barrel, right * .858f, v(.068f, .18f, .185f), trim, 0);
        if (u.howitzer)
        {
            rot(barrel, 0, 0, 22);
            rod(barrel, V.zero, right * 1.27f, .116f, gunmetal, 1, 9);
            box(barrel, right * 1.14f, v(.34f, .28f, .30f), rubber);
            box(barrel, right * 1.08f, v(.13f, .30f, .33f), amber, 0);
            box(turret, v(-.25f, .436f), v(.65f, .19f, .72f), gunmetal);
            for (int i = -1; i <= 1; i++)
                box(turret, v(-.25f + i * .19f, .542f), v(.105f, .042f, .71f), amber, 0);
        }
        var wreck = group(unit);
        box(wreck, up * .19f, v(1.53f, .28f, 1.04f), 0x302d32, .094f);
        for (int k = -1; k <= 1; k += 2)
            rot(box(wreck, v(.25f * k, .36f, .115f * k), v(.692f, .247f, .626f), 0x38363b), 23 * k, k * 17, 18);
        rot(box(wreck, v(.4f, .41f), v(1.37f, .126f, .119f), 0x221e23), 12, -44, -13);
        return () =>
        {
            unit.localPosition = u.pos;
            show(hull, u.alive); show(turret, u.alive); show(wreck, !u.alive);
            if (!u.alive) { rot(wreck, 0, u.yaw); return; }
            rot(hull, 0, u.yaw, Sin(u.moved * 8.5f) * .95f);
            rot(turret, 0, u.aim);
            barrel.localPosition = v(.45f - .202f * (1 - sm(0, .287f, battle.t - u.fired)), .17f);
        };
    }

    static float flightHeight(float time) => 1.61f + .101f * Sin(time * 4.25f);
    void rotor(T pivot, int count, float reach)
    {
        for (int k = 0; k < count; k++)
        {
            var blade = rot(group(pivot), 0, k * 360f / count);
            box(blade, right * (reach * .556f), v(.882f * reach, .028f, .063f * reach), 0x203142, 0);
            box(blade, right * (reach * .944f), v(.085f * reach, .037f, .07f * reach), 0xffc74b, 0);
        }
    }

    System.Action gunship(Unit u)
    {
        const int hull = 0x134456, sea = 0x0c999b, glass = 0x112639, window = 0x78edff;
        var deck = group(scene);
        shadow(deck, V.zero, 2.73f, 1.88f, .44f);
        var body = group(deck);
        ball(body, V.zero, v(2.15f, .795f, .817f), hull, 14, true);
        ball(body, v(.39f, .17f), v(1.424f, .712f, .691f), glass, 16, true);
        ball(body, v(.585f, .288f), v(1.012f, .467f, .698f), 0x1a9ebe, 12, true);
        rod(body, v(-.55f, .10f), v(-2.386f, .388f), .256f, sea, .34f, 9);
        rot(box(body, v(-2.23f, .626f), v(.376f, .79f, .096f), hull, .027f), 0, 0, 23);
        box(body, v(-2.36f, .926f), v(.253f, .112f, .11f), amber, .014f);
        box(body, v(-1.89f, .39f), v(.40f, .10f, 1.08f), sea);
        box(body, v(-.34f, .304f), v(.71f, .39f, .663f), sea, .102f);
        for (int s = -1; s <= 1; s += 2)
        {
            V aft = v(-.57f, .314f, s * .335f);
            rod(body, aft - right * .39f, aft + right * .47f, .169f, hull, 1.14f, 9);
            rod(body, aft - right * .405f, aft - right * .296f, .125f, glass, 1, 9);
            box(body, v(.084f, -.017f, s * .68f), v(.62f, .103f, .826f), sea);
            box(body, v(.085f, .04f, s * .919f), v(.60f, .043f, .146f), amber, 0);
            rod(body, v(-.371f, -.098f, s * .734f), v(.605f, -.098f, s * .734f), .131f, gunmetal, 1, 9);
            box(body, v(.551f, -.10f, s * .732f), v(.097f, .238f, .258f), amber);
            rod(body, v(.267f, -.039f, s * .352f), v(.136f, .479f, s * .15f), .044f, hull);
            rod(body, v(.763f, -.103f, s * .325f), v(.45f, .478f, s * .156f), .045f, hull);
            rod(body, v(.70f, .21f, s * .32f), v(.488f, .311f, s * .34f), .038f, lit(window));
            for (int j = -1; j <= 1; j += 2) rod(body, v(.42f * j, -.20f, s * .211f), v(.501f * j, -.52f, s * .387f), .041f, steel);
            rod(body, v(-.76f, -.521f, s * .383f), v(.77f, -.52f, s * .383f), .044f, gunmetal);
            orb(body, v(.06f, .056f, 1.11f * s), .149f, lit(s == 1 ? 0xff5739 : 0x4dff99));
        }
        orb(body, v(.824f, -.208f), .311f, gunmetal);
        orb(body, v(.954f, -.185f), .13f, lit(0xfff5bd));
        cyl(body, up * .631f, .076f, .393f, gunmetal, 1, 10);
        var main = group(body, up * .81f);
        rotor(main, 4, 1.748f);
        cyl(main, V.zero, .171f, .165f, steel, .82f, 12);
        var rear = rot(group(body, v(-2.326f, .58f, -.102f)), 90);
        var hub = group(rear);
        rotor(hub, 3, .38f);
        halo(body, up * .82f, 3.46f, 3.46f, 0x354860, .18f, .235f, true);
        return () =>
        {
            deck.localPosition = u.pos;
            float t = battle.t;
            body.localPosition = up * flightHeight(t);
            rot(body, 2 * Sin(t * 3), u.aim, Sin(t * 2.44f) * 1.8f - u.velocity.magnitude * 2.45f);
            rot(main, 0, t * 815);
            rot(hub, 0, -t * 1270);
        };
    }
}
