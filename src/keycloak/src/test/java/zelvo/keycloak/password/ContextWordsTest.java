package zelvo.keycloak.password;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.util.List;
import java.util.Set;
import org.junit.jupiter.api.Test;

class ContextWordsTest {

    private static final Set<String> WORDS = ContextWords.from(List.of(
        "demo-municipality", "Demo Municipality", "بلدية العرض التوضيحي", "support.municipality.gov.ae\nwww.example-entity.ae"));

    @Test
    void product_names_are_always_words() {
        Set<String> words = ContextWords.from(List.of());
        assertTrue(words.contains("zelvo"));
        assertTrue(words.contains("زيلفو"));
        assertNotNull(ContextWords.found("MyZelvo-Account-2026", words));
    }

    @Test
    void names_slugs_and_host_labels_are_found_after_folding() {
        assertEquals("municipality", ContextWords.found("Municipality#2026!!", WORDS));
        assertNotNull(ContextWords.found("demomunicipality-x", WORDS));
        assertNotNull(ContextWords.found("ExampleEntity2026", WORDS));
        // Arabic: diacritics and letter forms do not hide the word.
        assertNotNull(ContextWords.found("بَلَدِيّة٢٠٢٦كلمة", WORDS));
    }

    @Test
    void short_and_generic_parts_are_not_words() {
        assertFalse(WORDS.contains("ae"));
        assertFalse(WORDS.contains("gov"));
        assertFalse(WORDS.contains("support"));
        assertNull(ContextWords.found("correct horse battery staple", WORDS));
        assertNull(ContextWords.found(null, WORDS));
    }
}
