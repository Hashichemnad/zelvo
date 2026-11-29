package zelvo.keycloak.password;

import org.keycloak.Config;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.KeycloakSessionFactory;
import org.keycloak.policy.PasswordPolicyProvider;
import org.keycloak.policy.PasswordPolicyProviderFactory;

/** Registers the policy {@code zelvoContextWords} (task M3). */
public final class ContextWordsPasswordPolicyProviderFactory implements PasswordPolicyProviderFactory {

    /** Policy id in the realm's password policy string. */
    public static final String ID = "zelvoContextWords";

    @Override
    public PasswordPolicyProvider create(KeycloakSession session) {
        return new ContextWordsPasswordPolicyProvider(session);
    }

    @Override
    public void init(Config.Scope config) {
    }

    @Override
    public void postInit(KeycloakSessionFactory factory) {
    }

    @Override
    public void close() {
    }

    @Override
    public String getId() {
        return ID;
    }

    @Override
    public String getDisplayName() {
        return "Not the organisation's words (Zelvo)";
    }

    @Override
    public String getConfigType() {
        return null;
    }

    @Override
    public String getDefaultConfigValue() {
        return null;
    }

    @Override
    public boolean isMultiplSupported() {
        return false;
    }
}
