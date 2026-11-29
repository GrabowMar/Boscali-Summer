"""Storytelling kinds (map polish WP7): one module per kind, kit/story_<kind>.py, each exporting KINDS rows."""

import importlib

KINDS = ()
for _name in ("frigate", "aircraft_wreck", "trench_line", "relief_camp", "stilt_house"):  # fixed order: shapes append
    try:
        KINDS += importlib.import_module(f"{__package__}.story_{_name}").KINDS
    except ModuleNotFoundError as e:
        if e.name != f"{__package__}.story_{_name}":
            raise  # a present module with a broken import must fail loudly, not vanish from the kit
