using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the VS-4: its outline, its self-test, what each screen shows.</summary>
internal static class SkylarkGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_Skylark", "VS-4", "SKYLARK", 0x63D6D0, Outline(),
        new[]
        {
            "BUS|HIGH VOLTAGE, BATTERY",
            "CONTROLS|FAN VANES, CANARDS",
            "FANS|FOUR DUCTS, TILT DRIVES",
            "TURBINE|GENERATOR SET",
            "COIL GUN|CAPACITORS",
            "MAST|MOTOR AND LINK",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("SkylarkBootPane", 40f, 25f, 72f),
            new CockpitGlassScreen("SkylarkFlightStrip", 46.5f, 9.2f, 74f, "DRV", "SYS", "STO", "ENG"),
        },
        () => new GlassPage[] { new SkylarkDrivePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 8.23f, length: 11.63f,
        top: "-1 1000 -3 932 -12 929 -12 897 -48 764 -60 765 -63 795 -63 751 -55 747 -61 707 -164 527 -177 528 -195 571 -248 624 -312 651 -391 651 -440 631 -512 564 -537 503 -537 429 -509 361 -457 309 -407 288 -313 281 -252 307 -195 361 -171 417 -125 409 -153 165 -167 127 -216 56 -233 3 -653 -240 -675 -239 -683 -291 -696 -289 -704 -265 -708 -428 -699 -448 -695 -421 -680 -420 -675 -455 -672 -443 -657 -441 -653 -463 -653 -440 -624 -436 -621 -457 -621 -432 -593 -428 -591 -452 -585 -424 -507 -412 -504 -425 -499 -408 -235 -361 -145 -493 -135 -495 -127 -539 -183 -579 -264 -608 -288 -552 -340 -500 -407 -472 -483 -472 -544 -497 -603 -553 -629 -617 -629 -695 -603 -760 -548 -815 -484 -841 -407 -841 -341 -815 -288 -761 -264 -704 -185 -716 -108 -757 -109 -772 -164 -857 -180 -860 -184 -921 -171 -1000 -168 -976 -149 -969 -145 -983 -145 -959 -93 -919 -83 -919 -81 -928 -7 -932 81 -928 83 -919 93 -919 145 -959 145 -983 149 -969 168 -976 171 -1000 171 -984 179 -980 183 -872 179 -859 164 -857 109 -772 108 -757 187 -716 261 -703 288 -761 341 -815 405 -841 483 -841 548 -815 603 -760 629 -695 629 -617 603 -553 549 -500 483 -472 407 -472 340 -500 288 -552 264 -609 187 -581 133 -545 127 -528 135 -495 145 -493 233 -363 499 -408 504 -425 507 -412 585 -424 591 -452 593 -428 621 -432 621 -457 624 -436 653 -440 656 -463 657 -441 672 -443 675 -455 680 -420 695 -421 697 -445 705 -447 704 -265 696 -289 681 -289 675 -239 651 -239 231 5 216 56 167 127 153 165 125 409 171 417 195 361 252 307 315 281 391 281 457 309 509 361 537 429 537 503 509 571 456 624 392 651 313 651 248 624 195 571 177 528 164 527 61 707 55 747 63 751 63 795 60 765 48 764 12 896 12 929 3 932 -1 1000;-420 -719 -384 -717 -323 -763 -323 -775 -359 -804 -413 -821 -420 -719;384 -717 420 -719 413 -821 364 -807 323 -775 327 -759 384 -717;421 -488 477 -489 523 -507 519 -524 488 -553 461 -596 444 -596 431 -572 421 -488;-520 -504 -468 -488 -419 -491 -431 -572 -444 -596 -463 -595 -488 -553 -521 -520 -520 -504;-337 404 -311 405 -285 391 -241 349 -241 337 -285 309 -321 301 -337 404;336 405 321 301 288 308 241 337 241 349 289 393 311 405 336 405;517 505 521 447 513 415 403 452 404 464 453 476 505 507 517 505;-517 505 -505 507 -453 476 -404 464 -403 452 -513 415 -521 447 -517 505;-477 -717 -456 -719 -433 -827 -479 -824 -524 -807 -477 -717;457 -717 481 -721 524 -807 479 -824 433 -827 457 -717;436 608 447 608 487 571 505 540 504 527 401 528 412 569 436 608;-435 607 -412 569 -401 528 -504 527 -505 540 -479 580 -448 607 -435 607;185 463 271 464 303 457 304 445 260 408 193 408 185 463;-304 456 -271 464 -187 464 -191 412 -260 408 -304 445 -304 456;327 635 400 628 387 577 356 527 341 529 327 635;-399 629 -325 633 -344 527 -359 529 -385 575 -399 629;-387 -661 -277 -659 -283 -709 -333 -715 -385 -673 -387 -661;276 -660 385 -660 387 -672 333 -715 287 -715 276 -660;376 -501 388 -503 397 -596 375 -596 321 -551 335 -527 376 -501;-387 -501 -361 -508 -321 -540 -321 -551 -375 -596 -399 -595 -387 -501;505 -584 540 -527 553 -525 587 -563 597 -595 507 -596 505 -584;-597 -581 -567 -537 -541 -525 -505 -595 -596 -596 -597 -581;-387 403 -373 399 -369 367 -376 300 -431 316 -387 403;376 403 389 400 431 328 429 315 389 300 375 301 371 331 376 403;-615 -653 -548 -656 -515 -667 -513 -679 -605 -709 -615 -653;513 -668 561 -653 615 -653 605 -709 515 -680 513 -668;399 401 483 372 484 359 453 329 436 327 399 401;-400 403 -399 389 -436 327 -449 327 -483 357 -483 372 -400 403;-251 603 -228 583 -228 572 -281 527 -295 527 -279 576 -261 603 -251 603;251 603 261 603 279 576 295 527 281 527 228 572 228 583 251 603;193 524 279 524 297 508 297 497 189 497 193 524;-297 508 -279 524 -193 524 -188 499 -296 496 -297 508;281 -609 293 -608 348 -643 349 -655 277 -656 281 -609;-281 -609 -277 -656 -348 -655 -345 -641 -293 -608 -281 -609;543 -717 599 -719 573 -768 560 -767 541 -731 543 -717;-597 -717 -541 -719 -561 -768 -573 -768 -587 -751 -597 -717;-279 620 -277 608 -317 567 -328 567 -321 629 -279 620;280 620 321 629 328 567 317 567 279 607 280 620;199 540 215 567 227 568 261 539 261 528 200 527 199 540;-199 540 -200 527 -261 528 -261 539 -227 568 -216 568 -199 540;293 -580 309 -555 320 -555 353 -584 353 -595 307 -596 293 -591 293 -580;-293 -580 -293 -591 -307 -596 -353 -595 -353 -584 -320 -555 -309 -555 -293 -580;489 -631 501 -599 564 -600 563 -612 489 -631;-563 -600 -501 -599 -489 -631 -559 -613 -563 -600;-248 404 -200 405 -199 392 -217 364 -228 364 -248 404;199 404 247 405 248 392 228 364 217 364 199 404;389 501 396 524 469 523 464 509 389 501;-469 523 -396 524 -389 501 -464 509 -469 523;507 -744 517 -744 549 -779 545 -795 528 -796 505 -756 507 -744;-507 -744 -505 -756 -528 -796 -544 -795 -549 -779 -517 -744 -507 -744;683 -308 695 -309 693 -403 681 -401 683 -308;-693 -308 -681 -309 -683 -403 -695 -401 -693 -308",
        side: "-1000 191 -975 187 -965 155 -983 152 -957 151 -885 -3 -888 -17 -932 -25 -928 -76 -879 -84 -873 -111 -799 -131 -699 -113 -631 -129 -631 -144 -619 -147 -591 -133 -580 -144 -555 -140 -547 -149 -471 -156 -475 -191 -451 -191 -429 -171 -416 -177 -396 -168 -363 -177 -271 -181 -207 -197 -195 -211 -127 -207 -125 -197 -92 -187 124 -184 127 -195 136 -184 272 -177 283 -193 305 -173 677 -123 701 -124 696 -180 757 -167 929 -169 929 -147 768 -149 772 -113 920 -93 1000 -92 915 -89 655 -51 648 -7 495 -7 469 17 429 15 236 71 60 93 -93 93 -107 113 -124 89 -184 91 -192 83 -253 79 -293 116 -317 116 -309 71 -335 69 -348 85 -361 85 -360 64 -465 57 -476 48 -531 41 -563 67 -563 77 -483 79 -472 136 -477 160 -629 160 -655 184 -685 160 -837 160 -867 189 -859 205 -889 211 -981 204 -984 191 -1000 191",
        front: "-1000 -100 -1000 -119 -963 -116 -960 -207 -724 -199 -723 -215 -745 -247 -707 -251 -680 -247 -703 -215 -701 -197 -445 -191 -443 -215 -465 -247 -428 -251 -400 -247 -423 -215 -421 -189 -353 -188 -347 -219 -171 -212 -144 -235 -140 -249 -112 -263 -63 -263 -59 -275 -55 -263 -24 -263 -32 -295 -5 -297 33 -295 24 -263 55 -263 59 -275 63 -263 112 -263 140 -249 144 -235 171 -212 347 -219 353 -188 423 -191 423 -215 400 -247 465 -247 443 -215 445 -191 701 -197 703 -215 680 -247 745 -247 723 -215 724 -199 960 -207 963 -116 1000 -119 1000 -100 963 -103 959 0 947 0 944 -11 535 -5 500 25 449 -4 249 3 249 32 232 56 233 73 333 144 357 139 383 112 601 108 623 61 635 61 657 108 875 112 891 211 879 227 668 227 632 260 611 251 589 227 380 227 356 220 345 229 344 213 297 213 248 193 249 163 175 95 152 97 151 111 259 284 252 297 129 108 91 116 76 131 17 135 3 164 -9 157 -17 135 -76 131 -91 116 -129 108 -251 297 -261 291 -151 111 -152 97 -175 95 -249 163 -247 193 -297 213 -344 213 -345 229 -356 220 -380 227 -589 227 -612 252 -632 260 -668 227 -885 225 -889 189 -875 112 -657 108 -635 61 -623 61 -601 108 -383 112 -357 139 -333 144 -237 77 -232 56 -248 35 -248 4 -449 -4 -500 25 -535 -5 -944 -11 -947 0 -959 0 -963 -103 -1000 -100;-943 -28 -816 -27 -804 -33 -760 -27 -743 -123 -527 -127 -509 -173 -941 -192 -943 -28;943 -28 941 -192 509 -172 527 -127 743 -123 760 -27 804 -33 816 -27 943 -28;359 -127 469 -127 485 -171 353 -167 359 -127;-485 -171 -469 -127 -359 -127 -353 -167 -485 -171");
}

/// <summary>The drive at a glance: where the four fans point and how they are, height, climb, battery, mast.</summary>
internal sealed class SkylarkDrivePage : GlassPage
{
    public override string Code => "DRV";
    public override string Title => "DRIVE";

    public float FanAngle, Charge = 1f;
    public string Mode = "PLANE", Power = "HYBRID", Mast = "STOWED";
    public GlassLevel ModeLevel, PowerLevel, MastLevel;
    /// <summary>Front left, front right, rear left, rear right, 0 to 1.</summary>
    public readonly float[] Fans = { 1f, 1f, 1f, 1f };

    // Where the ducts stand in the outline.
    private static readonly float[] X = { -0.36f, 0.36f, -0.46f, 0.46f }, Y = { 0.47f, 0.47f, -0.64f, -0.64f };

    public override void Sample(int state)
    {
        FanAngle = state == 0 ? 90f : 170f;
        Charge = state == 1 ? 0.08f : 0.64f;
        Mode = state == 0 ? "DRONE" : "BRAKE";
        ModeLevel = state == 0 ? GlassLevel.None : GlassLevel.Caution;
        Power = state == 1 ? "BATTERY ONLY" : "HYBRID";
        PowerLevel = state == 1 ? GlassLevel.Caution : GlassLevel.None;
        Mast = state == 0 ? "UP" : "MOVING";
        MastLevel = state == 0 ? GlassLevel.Normal : GlassLevel.Caution;
        if (state == 1) { Fans[1] = 0f; Fans[2] = 0.5f; }
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float w = a.H * 1.95f;
        GlassRect fans = a.Left(w), rest = a.AfterLeft(w);
        g.Fill(fans, GlassInk.Card);
        float r = a.H * 0.5f - 3f, cx = fans.X + r + 4f, cy = fans.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r, GlassInk.Accent, GlassRules.Hair, 1f, 0.75f);
        for (int i = 0; i < 4; i++)
        {
            float health = Fans[i];
            GlassInk ink = health <= 0.01f ? GlassInk.Warning : health < 0.75f ? GlassInk.Caution : GlassInk.Normal;
            float x = cx + X[i] * r, y = cy - Y[i] * r;
            if (health <= 0.01f) { g.Line(x - 3f, y - 3f, x + 3f, y + 3f, ink, GlassRules.Bold); g.Line(x - 3f, y + 3f, x + 3f, y - 3f, ink, GlassRules.Bold); }
            else g.Dot(x, y, 2.6f, ink);
        }
        // The tilt from the side: 0 blows aft, 90 down, 170 forward to brake.
        float px = fans.Right - 23f, py = fans.Y + 13f, len = a.H - 22f;
        double t = FanAngle * System.Math.PI / 180.0;
        float nx = (float)System.Math.Cos(t), ny = (float)System.Math.Sin(t);
        float reach = System.Math.Min(len, 18f);
        g.Arc(px, py, reach, 90f, 270f, GlassInk.Line, 1.4f);
        g.Line(px, py, px + nx * reach, py + ny * reach, GlassInk.Data, 2.4f);
        g.Dot(px, py, 2.4f, GlassInk.Label);
        g.Number(fans.Right - 4f, fans.Bottom - 8f, FanAngle, 0, GlassRules.Large, GlassInk.Data, GlassAlign.Right, false, 0, "°");

        GlassParts.State(g, rest.Column(0, 5).Row(0, 2), "FANS", Mode, GlassRules.Ink(ModeLevel, GlassInk.Info));
        GlassParts.State(g, rest.Column(0, 5).Row(1, 2), "MAST", Mast, GlassRules.Ink(MastLevel));
        GlassParts.Value(g, rest.Column(1, 5), "HEIGHT", d.HeightShown, !d.Imperial && d.Height < 100f ? 1 : 0, d.LengthUnit, GlassInk.Data, GlassRules.Huge);
        GlassParts.Value(g, rest.Column(2, 5), "CLIMB", d.ClimbShown, !d.Imperial && System.Math.Abs(d.Climb) < 100f ? 1 : 0, d.ClimbUnit, GlassInk.Data, GlassRules.Huge, true);
        GlassInk battery = Charge < 0.05f ? GlassInk.Warning : Charge < 0.15f ? GlassInk.Caution : GlassInk.Data;
        GlassRect cell = rest.Column(3, 5);
        GlassParts.Value(g, cell, "BATTERY", Charge * 100f, Charge < 0.1f ? 1 : 0, "%", battery, GlassRules.Huge);
        GlassParts.Bar(g, new GlassRect(cell.X, cell.Bottom - 2.2f, cell.W, 2.2f), Charge, battery == GlassInk.Data ? GlassInk.Accent : battery);
        GlassParts.State(g, rest.Column(4, 5).Row(0, 2), "POWER", Power, GlassRules.Ink(PowerLevel));
        GlassParts.Value(g, rest.Column(4, 5).Row(1, 2), "FUEL", d.Fuel * 100f, 0, "%", GlassParts.FuelInk(d.Fuel), GlassRules.Value);
    }
}
