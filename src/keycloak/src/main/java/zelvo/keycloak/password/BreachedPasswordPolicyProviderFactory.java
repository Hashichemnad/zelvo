package zelvo.keycloak.password;

import java.net.http.HttpClient;
import java.time.Duration;
import org.keycloak.Config;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.KeycloakSessionFactory;
import org.keycloak.policy.PasswordPolicyProvider;
import org.keycloak.policy.PasswordPolicyProviderFactory;

/**
 * Registers the policy {@code zelvoBreachedPassword} (task M3). The Zelvo API's internal range
 * address and the shared token come from the environment ({@code ZELVO_PASSWORD_CHECK_URL},
 * {@code ZELVO_PASSWORD_CHECK_TOKEN}); the Zelvo API adds the policy to realms only when the
 * operator turned the check on.
 */
public final class BreachedPasswordPolicyProviderFactory implements PasswordPolicyProviderFactory {

    /** Policy id in the realm's password policy string. */
    public static final String ID = "zelvoBreachedPassword";

    private HttpClient client;
    private String rangeUrl;
    private String token;

    @Override
    public PasswordPolicyProvider create(KeycloakSession session) {
        return new BreachedPasswordPolicyProvider(client, rangeUrl, token);
    }

    @Override
    public void init(Config.Scope config) {
        rangeUrl = System.getenv("ZELVO_PASSWORD_CHECK_URL");
        token = System.getenv("ZELVO_PASSWORD_CHECK_TOKEN");
        // Straight to the Zelvo API on the internal network, never through a proxy.
        client = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(3)).followRedirects(HttpClient.Redirect.NEVER)
            .proxy(HttpClient.Builder.NO_PROXY).build();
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
        return "Not in breached-password lists (Zelvo)";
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
