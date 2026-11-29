package zelvo.keycloak.password;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.util.UUID;
import org.junit.jupiter.api.Test;

class PwnedRangeTest {

    @Test
    void the_hash_is_upper_case_hex_sha1() {
        // SHA-1 of the empty string, a published test vector.
        assertEquals("DA39A3EE5E6B4B0D3255BFEF95601890AFD80709", PwnedRange.sha1(""));
    }

    @Test
    void a_suffix_with_a_count_is_breached_and_padding_is_not() {
        // A password made at run time; its range answer is built here.
        String hash = PwnedRange.sha1(UUID.randomUUID().toString());
        String suffix = hash.substring(5);
        String other = "0".repeat(35);
        assertTrue(PwnedRange.breached(other + ":3\r\n" + suffix + ":42\r\n", suffix));
        assertTrue(PwnedRange.breached(suffix.toLowerCase() + ":1", suffix));
        assertFalse(PwnedRange.breached(other + ":3\r\n" + suffix + ":0\r\n", suffix));
        assertFalse(PwnedRange.breached(other + ":3", suffix));
        assertFalse(PwnedRange.breached(null, suffix));
    }
}
