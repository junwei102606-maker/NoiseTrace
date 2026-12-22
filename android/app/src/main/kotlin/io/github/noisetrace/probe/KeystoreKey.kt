package io.github.noisetrace.probe

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import io.github.noisetrace.probe.core.DeviceKey
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.Signature
import java.security.spec.ECGenParameterSpec

/**
 * The key by which the PC recognises this phone. It is made inside the Android Keystore (in secure hardware where the phone has
 * it) and can be used but not read, not even by this app. Made on first use; [forget] destroys it.
 */
class KeystoreKey : DeviceKey {
    private val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }

    override val publicKey: ByteArray
        get() {
            entry()
            return store.getCertificate(ALIAS).publicKey.encoded
        }

    override fun sign(data: ByteArray): ByteArray = Signature.getInstance("SHA256withECDSA").run {
        initSign(entry())
        update(data)
        sign()
    }

    @Synchronized
    fun forget() = store.deleteEntry(ALIAS)

    @Synchronized
    private fun entry(): PrivateKey {
        if (!store.containsAlias(ALIAS)) {
            KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").run {
                initialize(
                    KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
                        .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
                        .setDigests(KeyProperties.DIGEST_SHA256)
                        .build()
                )
                generateKeyPair()
            }
        }
        return store.getKey(ALIAS, null) as PrivateKey
    }

    private companion object {
        const val ALIAS = "noisetrace-phone"
    }
}
