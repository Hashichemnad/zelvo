package zelvo.keycloak.password;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.RealmModel;
import org.keycloak.models.UserModel;
import org.keycloak.policy.PasswordPolicyProvider;
import org.keycloak.policy.PolicyError;

/**
 * Task M3: refuses passwords that contain the organisation's own words (see {@link ContextWords}):
 * the realm's name and display name and every realm attribute whose name starts with
 * {@value #ATTRIBUTE_PREFIX}, which the Zelvo API writes with the tenant's names and hosts.
 */
public final class ContextWordsPasswordPolicyProvider implements PasswordPolicyProvider {

    /** Realm attributes holding context words, one per line. */
    public static final String ATTRIBUTE_PREFIX = "zelvo.passwordContextWords";

    /** Message key of the refusal (the zelvo login theme words it in English and Arabic). */
    public static final String ERROR = "invalidPasswordContextWordsMessage";

    private final KeycloakSession session;

    ContextWordsPasswordPolicyProvider(KeycloakSession session) {
        this.session = session;
    }

    @Override
    public PolicyError validate(RealmModel realm, UserModel user, String password) {
        return check(realm, password);
    }

    @Override
    public PolicyError validate(String user, String password) {
        return check(session.getContext().getRealm(), password);
    }

    static List<String> valuesOf(RealmModel realm) {
        List<String> values = new ArrayList<>();
        if (realm == null) {
            return values;
        }

        values.add(realm.getName() == null ? null : realm.getName().replaceFirst("^zelvo-", ""));
        values.add(realm.getDisplayName());
        Map<String, String> attributes = realm.getAttributes();
        if (attributes != null) {
            attributes.forEach((key, value) -> {
                if (key != null && key.startsWith(ATTRIBUTE_PREFIX)) {
                    values.add(value);
                }
            });
        }

        return values;
    }

    private static PolicyError check(RealmModel realm, String password) {
        return ContextWords.found(password, ContextWords.from(valuesOf(realm))) == null ? null : new PolicyError(ERROR);
    }

    @Override
    public Object parseConfig(String value) {
        return null;
    }

    @Override
    public void close() {
    }
}
