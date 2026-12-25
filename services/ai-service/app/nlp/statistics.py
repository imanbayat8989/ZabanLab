"""Basic text statistics with explicit counting rules.

Rules:
- Character counts use Unicode code points (Python string length). ZWNJ counts as
  a character, not as whitespace. Emoji sequences count each code point.
- Character counts without whitespace exclude any character where str.isspace()
  is true. ZWNJ and punctuation are not whitespace.
- Token and word counts come from the tokens returned by the pipeline after
  optional stop-word removal.
- Sentence count uses the dependency-free heuristic in split_sentences.
- averageWordLength is the mean code-point length of word tokens including
  internal ZWNJ; it is null when there are no word tokens and rounded to 4 digits.
- uniqueTokenCount counts distinct token texts across all token types;
  uniqueWordCount counts distinct word token texts only. Both are case-sensitive.
- topWords uses word tokens, sorted by count descending then text ascending.
"""

from __future__ import annotations

from collections import Counter

from app.nlp.models.statistics import TextStatistics, TopWord
from app.nlp.models.token import Token, TokenType
from app.nlp.tokenizer import split_sentences


def _count_without_whitespace(text: str) -> int:
    return sum(1 for character in text if not character.isspace())


def compute_statistics(
    raw_text: str,
    normalized_text: str,
    tokens: list[Token],
    *,
    include_top_words: bool = False,
    top_words_limit: int = 20,
) -> TextStatistics:
    type_counts = Counter(token.type for token in tokens)
    word_tokens = [token for token in tokens if token.type == TokenType.word]
    word_counts = Counter(token.text for token in word_tokens)

    average_word_length: float | None = None
    if word_tokens:
        average_word_length = round(
            sum(len(token.text) for token in word_tokens) / len(word_tokens),
            4,
        )

    top_words: list[TopWord] = []
    if include_top_words and word_counts:
        ordered = sorted(word_counts.items(), key=lambda item: (-item[1], item[0]))
        top_words = [
            TopWord(text=text, count=count)
            for text, count in ordered[:top_words_limit]
        ]

    lines = normalized_text.split("\n") if normalized_text else []

    return TextStatistics(
        rawCharacterCount=len(raw_text),
        rawCharacterCountWithoutWhitespace=_count_without_whitespace(raw_text),
        rawUtf8ByteCount=len(raw_text.encode("utf-8")),
        normalizedCharacterCount=len(normalized_text),
        normalizedCharacterCountWithoutWhitespace=_count_without_whitespace(normalized_text),
        normalizedUtf8ByteCount=len(normalized_text.encode("utf-8")),
        lineCount=len(lines),
        sentenceCount=len(split_sentences(normalized_text)),
        tokenCount=len(tokens),
        wordTokenCount=len(word_tokens),
        uniqueTokenCount=len({token.text for token in tokens}),
        uniqueWordCount=len(word_counts),
        averageWordLength=average_word_length,
        punctuationTokenCount=type_counts[TokenType.punctuation],
        numberTokenCount=type_counts[TokenType.number],
        urlTokenCount=type_counts[TokenType.url],
        emailTokenCount=type_counts[TokenType.email],
        mentionTokenCount=type_counts[TokenType.mention],
        hashtagTokenCount=type_counts[TokenType.hashtag],
        emojiTokenCount=type_counts[TokenType.emoji],
        symbolTokenCount=type_counts[TokenType.symbol],
        zwnjCount=normalized_text.count("\u200C"),
        digitCount=sum(1 for character in normalized_text if character.isdecimal()),
        topWords=top_words,
    )
