package zelvo.keycloak.password;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.HexFormat;
import java.util.Locale;

/**
 * Task M3 (ASVS V6.2.12): the k-anonymity range check of Have I Been Pwned's Pwned Passwords.
 * Only the first five characters of the password's SHA-1 hash leave Keycloak (to the Zelvo API,
 * which asks the range service through its outgoing-request policy); the answer lists the
 * remaining 35 characters of every breached hash in that range with its count, padded with
 * entries of count 0, and the comparison happens here.
 */
public final class PwnedRange {

    private PwnedRange() {
    }

    /** Upper-case hex SHA-1 of the password (UTF-8). */
    public static String sha1(String password) {
        try {
            byte[] hash = MessageDigest.getInstance("SHA-1").digest(password.getBytes(StandardCharsets.UTF_8));
            return HexFormat.of().withUpperCase().formatHex(hash);
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
    }

    /** Whether the range answer {@code body} lists {@code suffix} with a count above zero. */
    public static boolean breached(String body, String suffix) {
        if (body == null || suffix == null) {
            return false;
        }

        String wanted = suffix.toUpperCase(Locale.ROOT);
        for (String line : body.split("\r?\n")) {
            int colon = line.indexOf(':');
            if (colon == 35 && line.substring(0, colon).toUpperCase(Locale.ROOT).equals(wanted)) {
                try {
                    return Long.parseLong(line.substring(colon + 1).trim()) > 0;
                } catch (NumberFormatException e) {
                    return false;
                }
            }
        }

        return false;
    }
}
