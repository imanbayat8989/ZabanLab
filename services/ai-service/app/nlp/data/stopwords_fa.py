"""Curated Persian stop words for opt-in removal.

The list is territory for pipeline versioning: changing it changes results and
needs a new pipeline version. It is a small, reviewed set of common function
words, not an exhaustive linguistic list. It applies to exact word tokens only.
"""

from __future__ import annotations

PERSIAN_STOP_WORDS = frozenset(
    {
        "از",
        "به",
        "با",
        "در",
        "را",
        "که",
        "و",
        "یا",
        "این",
        "آن",
        "برای",
        "تا",
        "هم",
        "است",
        "هست",
        "بود",
        "بودند",
        "شد",
        "شده",
        "شود",
        "کرد",
        "کند",
        "بر",
        "روی",
        "زیر",
        "اما",
        "اگر",
        "پس",
        "چون",
        "نیز",
        "یک",
        "دو",
        "نه",
        "بله",
        "خیر",
        "چه",
        "چرا",
        "چگونه",
        "او",
        "من",
        "تو",
        "ما",
        "شما",
        "آنها",
        "خود",
        "همه",
        "هر",
        "هیچ",
        "دیگر",
        "بیشتر",
        "کمتر",
        "دارد",
        "دارند",
        "داشت",
    }
)
