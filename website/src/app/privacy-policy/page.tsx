import { AnimationContainer, SectionContainer } from '@/components';
import { HeroSection } from '@/components/sections';
import { generateMetadata as generateMetadataUtil } from '@/utils';
import { PrivacyPolicySections11To21 } from './sections-11-to-21';

export const metadata = generateMetadataUtil({
  title: 'Privacy Policy',
  description:
    'Privacy Policy for Spiderly - Learn how we handle information and your responsibilities when using Spiderly as a development tool.',
  path: '/privacy-policy',
});

const PrivacyPolicyPage = () => {
  return (
    <div className="mb-3">
      <HeroSection
        title="Privacy Policy"
        description="Learn how Spiderly handles information and your responsibilities when using it as a development tool."
      />

      <SectionContainer>
        <AnimationContainer>
          <div className="max-w-4xl mx-auto w-full prose prose-invert prose-p:text-muted-foreground prose-li:text-muted-foreground">
            <p className="text-sm text-muted-foreground">
              <strong>Effective Date:</strong> January 13, 2026
            </p>

            <h2>1. Introduction</h2>
            <p>
              This Privacy Policy describes how Spiderly (the &quot;Library&quot;) handles
              information when you use it as a developer tool. Spiderly is a free open-source code
              generation framework distributed via NuGet and GitHub that operates entirely on your
              local development machine.
            </p>

            <h2>2. Information We Do NOT Collect</h2>
            <p>Spiderly does not collect, transmit, store, or process any of the following:</p>
            <ul>
              <li>
                <strong>No Personal Information:</strong> We do not collect your name, email, or
                contact information
              </li>
              <li>
                <strong>No Usage Analytics:</strong> We do not track how you use the Library
              </li>
              <li>
                <strong>No Telemetry:</strong> We do not collect error reports, crash data, or
                performance metrics
              </li>
              <li>
                <strong>No Source Code:</strong> Your source code and generated code never leave
                your machine
              </li>
              <li>
                <strong>No Development Data:</strong> Entity definitions, database schemas, and
                configuration remain local
              </li>
              <li>
                <strong>No Network Communication:</strong> The Library does not &quot;phone
                home&quot; or connect to our servers
              </li>
            </ul>

            <h2>3. How Spiderly Works Locally</h2>
            <p>Spiderly is a development-time tool that:</p>
            <ol>
              <li>
                <strong>Reads</strong> your Entity Framework Core model definitions from your local
                codebase
              </li>
              <li>
                <strong>Analyzes</strong> attributes and metadata in your code
              </li>
              <li>
                <strong>Generates</strong> C# and TypeScript source files directly in your project
                folders
              </li>
              <li>
                <strong>Operates</strong> entirely on your development machine without internet
                connectivity
              </li>
            </ol>
            <p>
              All operations are performed locally using .NET Source Generators and the Spiderly CLI
              tool.
            </p>

            <h2>4. Data in Applications You Generate</h2>
            <p>
              While Spiderly itself collects no data, applications you build using Spiderly may
              collect and process user data. As the application developer, you are responsible for:
            </p>

            <h3>4.1 User Data Handling</h3>
            <p>Generated applications may include features that handle:</p>
            <ul>
              <li>
                <strong>Email Addresses:</strong> For authentication and login verification
              </li>
              <li>
                <strong>Authentication Tokens:</strong> JWT tokens and refresh tokens stored in
                cookies or local storage
              </li>
              <li>
                <strong>IP Addresses:</strong> Logged for security purposes and device tracking
              </li>
              <li>
                <strong>Browser/Device Information:</strong> Used to manage multiple sessions per
                user
              </li>
              <li>
                <strong>Uploaded Files:</strong> Documents and images stored in your configured
                storage provider
              </li>
              <li>
                <strong>Application-Specific Data:</strong> Any business data your application
                collects
              </li>
            </ul>

            <h3>4.2 Your Privacy Responsibilities</h3>
            <p>When you deploy applications built with Spiderly, you must:</p>
            <ul>
              <li>Create your own Privacy Policy for your application&apos;s end users</li>
              <li>Comply with applicable privacy laws (GDPR, CCPA, PIPEDA, etc.)</li>
              <li>Obtain appropriate user consent for data collection</li>
              <li>Implement data retention and deletion policies</li>
              <li>Secure user data with appropriate technical measures</li>
              <li>Disclose how you use third-party services</li>
            </ul>

            <h2>5. Third-Party Services Configuration</h2>
            <p>
              Spiderly generates code that integrates with third-party services you configure. Your
              use of these services is subject to their privacy policies:
            </p>

            <h3>5.1 Authentication Providers</h3>
            <ul>
              <li>
                <strong>Google OAuth 2.0:</strong> If you enable Google Sign-In, Google&apos;s
                Privacy Policy applies
              </li>
              <li>
                <strong>Email Verification:</strong> Uses your configured SMTP server (your email
                provider&apos;s policy applies)
              </li>
            </ul>

            <h3>5.2 File Storage Providers</h3>
            <ul>
              <li>
                <strong>Azure Blob Storage:</strong> Microsoft Azure Privacy Statement applies
              </li>
              <li>
                <strong>AWS S3:</strong> Amazon Web Services Privacy Notice applies
              </li>
              <li>
                <strong>Cloudinary:</strong> Cloudinary Privacy Policy applies
              </li>
              <li>
                <strong>Local Storage:</strong> Files stored on your server infrastructure
              </li>
            </ul>

            <h3>5.3 Database Systems</h3>
            <ul>
              <li>
                <strong>SQL Server:</strong> Data stored in your configured database
              </li>
              <li>
                <strong>PostgreSQL:</strong> Data stored in your configured database
              </li>
            </ul>

            <h3>5.4 Caching and Tokens</h3>
            <ul>
              <li>
                <strong>Redis:</strong> If configured, authentication tokens may be cached
              </li>
              <li>
                <strong>In-Memory Storage:</strong> Default token storage (cleared on application
                restart)
              </li>
            </ul>
            <p>You are responsible for:</p>
            <ul>
              <li>Selecting appropriate service providers</li>
              <li>Configuring services securely</li>
              <li>Protecting API keys and credentials</li>
              <li>Understanding each provider&apos;s data handling practices</li>
            </ul>

            <h2>6. Security Features in Generated Code</h2>
            <p>Spiderly generates code with built-in security features:</p>
            <ul>
              <li>
                <strong>JWT Token Authentication:</strong> Secure token-based authentication
              </li>
              <li>
                <strong>Email Verification Codes:</strong> Time-limited verification for login
              </li>
              <li>
                <strong>Password-Free Authentication:</strong> Reduces password security risks
              </li>
              <li>
                <strong>Refresh Token Rotation:</strong> Automatic token renewal with rotation
              </li>
              <li>
                <strong>IP Address Tracking:</strong> Detects suspicious login locations
              </li>
              <li>
                <strong>Device Management:</strong> Users can manage trusted devices
              </li>
              <li>
                <strong>Rate Limiting:</strong> Prevents abuse and brute-force attacks
              </li>
              <li>
                <strong>Token Invalidation:</strong> Logout invalidates all user tokens
              </li>
            </ul>
            <p>However, security of your deployed application remains your responsibility.</p>

            <h2>7. License Verification</h2>
            <p>Spiderly.Security contains license token validation code. This validation:</p>
            <ul>
              <li>Occurs locally on your machine during development</li>
              <li>Does not transmit license information to external servers</li>
              <li>Does not track or monitor license usage</li>
              <li>Does not collect information about your projects</li>
            </ul>

            <h2>8. Logging and Diagnostics</h2>
            <p>Spiderly uses standard .NET logging mechanisms. Logs are:</p>
            <ul>
              <li>Written to your local console during code generation</li>
              <li>Not transmitted to external servers</li>
              <li>Under your control (you can disable or configure logging)</li>
            </ul>
            <p>Generated applications may use Serilog for logging. You configure:</p>
            <ul>
              <li>What information is logged</li>
              <li>Where logs are stored</li>
              <li>How long logs are retained</li>
              <li>Who has access to logs</li>
            </ul>

            <h2>9. Cookies and Local Storage</h2>
            <p>
              Spiderly itself does not use cookies or browser storage. However, generated Angular
              applications may use:
            </p>
            <ul>
              <li>
                <strong>Cookies:</strong> For storing JWT authentication tokens
              </li>
              <li>
                <strong>Local Storage:</strong> For caching data and application state
              </li>
              <li>
                <strong>Session Storage:</strong> For temporary session data
              </li>
            </ul>
            <p>
              You must disclose this in your application&apos;s privacy policy and obtain user
              consent where required.
            </p>

            <h2>10. Data Minimization</h2>
            <p>Spiderly&apos;s generated code follows data minimization principles:</p>
            <ul>
              <li>Collects only data necessary for functionality</li>
              <li>Tokens have expiration times</li>
              <li>Verification codes are time-limited</li>
              <li>Unused refresh tokens are automatically cleaned up</li>
            </ul>
            <p>You should extend these practices to your custom business logic.</p>

            <PrivacyPolicySections11To21 />

            <hr className="my-8" />

            <p className="text-sm text-muted-foreground">
              <strong>Last Updated:</strong> January 13, 2026
            </p>
            <p className="text-sm text-muted-foreground">
              <strong>Version:</strong> 1.0
            </p>
          </div>
        </AnimationContainer>
      </SectionContainer>
    </div>
  );
};

export default PrivacyPolicyPage;
