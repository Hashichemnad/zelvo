package zelvo.keycloak.password;

import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.time.Duration;
import org.jboss.logging.Logger;
import org.keycloak.models.RealmModel;
import org.keycloak.models.UserModel;
import org.keycloak.policy.PasswordPolicyProvider;
import org.keycloak.policy.PolicyError;

/**
 * Task M3 (ASVS V6.2.12, optional, off by default): refuses passwords found in Have I Been Pwned's
 * Pwned Passwords. Keycloak asks the Zelvo API's internal address for the hash range (the API
 * reaches the range service through its outgoing-request policy). When the check cannot be made
 * (no internet, the API or the service not answering) the password is allowed and a warning is
 * logged, so sign-in never depends on an outside service.
 */
public final class BreachedPasswordPolicyProvider implements PasswordPolicyProvider {

    /** Message key of the refusal. */
    public static final String ERROR = "invalidPasswordBreachedMessage";

    private static final Logger LOG = Logger.getLogger(BreachedPasswordPolicyProvider.class);

    private final HttpClient client;
    private final String rangeUrl;
    private final String token;

    BreachedPasswordPolicyProvider(HttpClient client, String rangeUrl, String token) {
        this.client = client;
        this.rangeUrl = rangeUrl;
        this.token = token;
    }

    @Override
    public PolicyError validate(RealmModel realm, UserModel user, String password) {
        return validate((String) null, password);
    }

    @Override
    public PolicyError validate(String user, String password) {
        if (password == null || rangeUrl == null || rangeUrl.isBlank() || token == null || token.isBlank()) {
            return null;
        }

        String hash = PwnedRange.sha1(password);
        try {
            HttpRequest request = HttpRequest.newBuilder(URI.create(rangeUrl + hash.substring(0, 5)))
                .timeout(Duration.ofSeconds(5))
                .header("X-Zelvo-Internal-Token", token)
                .GET()
                .build();
            HttpResponse<String> response = client.send(request, HttpResponse.BodyHandlers.ofString());
            if (response.statusCode() != 200) {
                LOG.warnf("The breached-password check answered %d; the password was not checked.", response.statusCode());
                return null;
            }

            return PwnedRange.breached(response.body(), hash.substring(5)) ? new PolicyError(ERROR) : null;
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            return null;
        } catch (Exception e) {
            LOG.warnf("The breached-password check could not be made (%s); the password was not checked.", e.getClass().getSimpleName());
            return null;
        }
    }

    @Override
    public Object parseConfig(String value) {
        return null;
    }

    @Override
    public void close() {
    }
}
