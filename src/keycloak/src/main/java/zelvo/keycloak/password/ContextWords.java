package zelvo.keycloak.password;

import java.text.Normalizer;
import java.util.LinkedHashSet;
import java.util.Locale;
import java.util.Set;

/**
 * Task M3 (ASVS V6.1.2, V6.2.11): words a password must not contain because they belong to the
 * organisation: the product name (Zelvo and its Arabic name), the tenant's names in English and
 * Arabic, its slug and the labels of its hosts. Words and passwords are compared after folding:
 * lower case, Arabic diacritics and letter forms unified, and everything but letters and digits
 * removed, so "Demo-Municipality2026" contains "municipality". Words shorter than
 * {@link #MIN_LENGTH} characters are ignored, so short common words do not refuse passwords.
 */
public final class ContextWords {

    /** Shortest word checked. */
    public static final int MIN_LENGTH = 4;

    /** Always checked: the product's own names. */
    public static final Set<String> PRODUCT = Set.of("zelvo", "زيلفو");

    /** Parts of host names that say nothing about the organisation. */
    private static final Set<String> HOST_NOISE = Set.of("www", "com", "net", "org", "gov", "edu", "mil", "local", "localhost", "portal", "support", "help", "status", "auth");

    private ContextWords() {
    }

    /**
     * The words of {@code values}: each value (newline-separated lists allowed) folded whole and
     * split into words and host labels.
     */
    public static Set<String> from(Iterable<String> values) {
        Set<String> words = new LinkedHashSet<>();
        for (String word : PRODUCT) {
            words.add(fold(word));
        }

        for (String value : values) {
            if (value == null) {
                continue;
            }

            for (String line : value.split("\n")) {
                add(words, fold(line));
                for (String part : line.split("[\\s.\\-_/:@,]+")) {
                    if (!HOST_NOISE.contains(part.toLowerCase(Locale.ROOT))) {
                        add(words, fold(part));
                    }
                }
            }
        }

        return words;
    }

    /** The first word {@code password} contains, or null. */
    public static String found(String password, Set<String> words) {
        if (password == null) {
            return null;
        }

        String folded = fold(password);
        for (String word : words) {
            if (folded.contains(word)) {
                return word;
            }
        }

        return null;
    }

    /** Lower case, Arabic diacritics and tatweel removed, alef, teh marbuta and yeh forms unified, letters and digits only. */
    static String fold(String value) {
        String text = Normalizer.normalize(value, Normalizer.Form.NFKC).toLowerCase(Locale.ROOT);
        StringBuilder out = new StringBuilder(text.length());
        text.codePoints().forEach(c -> {
            if ((c >= 0x064B && c <= 0x065F) || c == 0x0670 || c == 0x0640) {
                return; // diacritics, superscript alef, tatweel
            }

            int folded = switch (c) {
                case 0x0622, 0x0623, 0x0625, 0x0671 -> 0x0627; // alef forms
                case 0x0629 -> 0x0647; // teh marbuta
                case 0x0649 -> 0x064A; // alef maqsura
                default -> c;
            };
            if (Character.isLetterOrDigit(folded)) {
                out.appendCodePoint(folded);
            }
        });
        return out.toString();
    }

    private static void add(Set<String> words, String word) {
        if (word.codePointCount(0, word.length()) >= MIN_LENGTH) {
            words.add(word);
        }
    }
}
