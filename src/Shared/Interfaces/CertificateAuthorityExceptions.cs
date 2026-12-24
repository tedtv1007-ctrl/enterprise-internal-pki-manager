using System;

namespace EnterprisePKI.Shared.Interfaces
{
    /// <summary>
    /// The request itself is unacceptable (malformed CSR, or refused by the CA). Retrying it unchanged will not help.
    /// </summary>
    public class CertificateRequestRejectedException : Exception
    {
        public CertificateRequestRejectedException(string message, Exception? innerException = null)
            : base(message, innerException) { }
    }

    /// <summary>
    /// The CA could not be reached, is not configured, or gave an unusable answer. No certificate was obtained.
    /// </summary>
    public class CertificateAuthorityUnavailableException : Exception
    {
        public CertificateAuthorityUnavailableException(string message, Exception? innerException = null)
            : base(message, innerException) { }
    }
}
