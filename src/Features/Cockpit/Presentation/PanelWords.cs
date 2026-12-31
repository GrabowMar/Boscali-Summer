using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The words of the aircraft's own instrument panel say what is low or gone: FUEL turns into BINGO on an amber plate, the bay of an empty weapon reads EMPTY
/// instead of ARMED. What the panel says, the glass leaves out. Panels without these words change nothing, and the glass keeps its own.
/// </summary>
internal sealed class PanelWords
{
    private const string FuelWord = "FUEL", ArmedWord = "ARMED";
    private const float FindS = 1f, ReadS = 0.25f, Grown = 1.25f;

    private Aircraft owner;
    private TacScreen screen;
    private PylonIndicator bays;
    private TMP_Text fuel;
    private Image plate;
    private Color fuelInk;
    private string fuelShown;
    private float next;

    /// <summary>The panel has a word for this, and it says it now.</summary>
    public bool Fuel { get; private set; }
    public bool Stores { get; private set; }

    public void Read(Aircraft aircraft, bool seen, in FuelState state, float now)
    {
        if (aircraft != owner) { owner = aircraft; screen = null; next = 0f; }
        if (aircraft == null) { Fuel = Stores = false; return; }
        if (now >= next)
        {
            next = now + (screen != null ? ReadS : FindS);
            if (screen == null) Find(aircraft);
            if (screen != null) Bays(aircraft);
        }
        FuelNow(state);
        Fuel = seen && fuel != null && fuel.isActiveAndEnabled;
        Stores = seen && bays != null && bays.isActiveAndEnabled && Tells(aircraft);
    }

    private void Find(Aircraft aircraft)
    {
        fuel = null;
        plate = null;
        fuelShown = null;
        bays = null;
        global::Cockpit cockpit = aircraft.cockpit != null ? aircraft.cockpit.GetComponentInChildren<global::Cockpit>(true) : null;
        screen = cockpit != null ? cockpit.tacScreen : null;
        if (screen == null) return;
        bays = screen.GetComponentInChildren<PylonIndicator>(true);
        StatusGauges gauges = screen.GetComponentInChildren<StatusGauges>(true);
        if (gauges == null) return;
        foreach (TMP_Text text in gauges.GetComponentsInChildren<TMP_Text>(true)) if (text.text == FuelWord) fuel = text;
    }

    private void FuelNow(in FuelState state)
    {
        if (fuel == null) return;
        string word = !state.Valid ? null : state.Bingo ? MfdStrings.Scope.Bingo : state.Joker ? MfdStrings.Scope.Joker : null;
        if (word == fuelShown) return;
        if (fuelShown == null) fuelInk = fuel.color;
        fuelShown = word;
        fuel.text = word ?? FuelWord;
        fuel.rectTransform.localScale = Vector3.one * (word != null ? Grown : 1f);
        if (plate == null && word != null)
        {
            // Behind the word, turned as it is turned: some panels lie on their side on the shared canvas.
            var go = new GameObject("BoscaliPlate", typeof(RectTransform), typeof(Image), typeof(LayoutElement)) { layer = fuel.gameObject.layer };
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            plate = go.GetComponent<Image>();
            plate.raycastTarget = false;
            plate.transform.SetParent(fuel.transform.parent, false);
            plate.transform.SetSiblingIndex(fuel.transform.GetSiblingIndex());
        }
        fuel.color = word != null ? Color.black : fuelInk;
        if (plate == null) return;
        plate.gameObject.SetActive(word != null);
        if (word == null) return;
        fuel.ForceMeshUpdate();
        RectTransform at = plate.rectTransform, words = fuel.rectTransform;
        Bounds ink = fuel.textBounds;
        at.localRotation = words.localRotation;
        at.localScale = words.localScale;
        at.position = words.TransformPoint(ink.center);
        at.sizeDelta = new Vector2(ink.size.x + ink.size.y * 0.8f, ink.size.y * 1.7f);
        Rgba amber = VanillaHudStyle.Tokens.CautionRgba;
        plate.color = new Color(amber.R, amber.G, amber.B);
    }

    private void Bays(Aircraft aircraft)
    {
        if (bays == null || bays.pylonElementSets == null) return;
        for (int i = 0; i < bays.pylonElementSets.Length; i++)
        {
            string word = Spent(aircraft, i) ? MfdStrings.Glass.Empty : ArmedWord, was = word == ArmedWord ? MfdStrings.Glass.Empty : ArmedWord;
            foreach (TextMeshProUGUI text in bays.pylonElementSets[i].pylonTexts) if (text != null && text.text == was) text.text = word;
        }
    }

    private static bool Spent(Aircraft aircraft, int bay)
    {
        if (!aircraft.weaponManager.HardpointsIndexes.TryGetValue(bay, out List<Weapon> weapons)) return false;
        int left = 0, full = 0;
        foreach (Weapon weapon in weapons)
        {
            if (weapon == null) continue;
            left += weapon.ammo;
            full += weapon.GetFullAmmo();
        }
        return StoresMath.Empty(left, full);
    }

    // Whether every bay of the selected weapon has a word of its own here.
    private bool Tells(Aircraft aircraft)
    {
        WeaponManager manager = aircraft.weaponManager;
        WeaponStation station = manager != null ? manager.currentWeaponStation : null;
        if (station == null || station.Weapons.Count == 0) return false;
        bool any = false;
        foreach (KeyValuePair<int, List<Weapon>> bay in manager.HardpointsIndexes)
        {
            bool holds = false;
            foreach (Weapon weapon in station.Weapons) holds |= bay.Value.Contains(weapon);
            if (!holds) continue;
            if (bay.Key >= bays.pylonElementSets.Length) return false;
            bool word = false;
            foreach (TextMeshProUGUI text in bays.pylonElementSets[bay.Key].pylonTexts) word |= text != null && (text.text == ArmedWord || text.text == MfdStrings.Glass.Empty);
            if (!word) return false;
            any = true;
        }
        return any;
    }

    /// <summary>Gives the panel its own words back.</summary>
    public void Release()
    {
        FuelNow(default);
        if (bays != null && bays.pylonElementSets != null)
            foreach (PylonIndicator.PylonElementSet set in bays.pylonElementSets)
                foreach (TextMeshProUGUI text in set.pylonTexts) if (text != null && text.text == MfdStrings.Glass.Empty) text.text = ArmedWord;
        if (plate != null) Object.Destroy(plate.gameObject);
        owner = null;
        screen = null;
        bays = null;
        fuel = null;
        plate = null;
        fuelShown = null;
        Fuel = Stores = false;
    }
}
