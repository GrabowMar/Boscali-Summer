"""Smoke test of every opskit assembly (not shipped): blender -b --factory-startup --python kit_test.py -- --out <dir> --render"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from opskit import *  # noqa: E402,F403

k = Kit("kittest", budget=400000, footprint=(40, 40))
k.ground(24, 20)
k.fence([(-11, -9), (11, -9), (11, 9), (-11, 9)], gate=(0, 0.5, 4.0))
k.shelter((4.0, 2.2, 2.0), (-5, 4, 0))
k.iso_container((4, 5, 0), rz=10)
k.genset((-6, -4, 0))
k.fuel_tank((-2, -5, 0), rz=90)
k.dish((5, -3, 0), 4.5, rz=200)
k.radome((0, 0, 0), 1.6)
k.lattice_mast((-9, 7, 0), 12)
k.hesco(6, at=(0, -7.5, 0))
k.sandbags(3, at=(3, 1, 0), rz=45)
k.frame_tent((14, 0, 0), 6, 4.5, rz=90)
k.camo_net((-16, 0, 0), 8, 6, 2.4)
k.light_tower((8, 7, 0))
k.light_pole((-10, -7, 0))
k.truck_6x6((18, -12, 0))
k.crates((-4, 7, 0))
k.drums((7, 1, 0))
k.cable_tray([(-5, 2.5), (0, 2.5), (0, 0)])
k.finish()
