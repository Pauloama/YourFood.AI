import { useEffect, useState } from 'react';
import { SafeAreaView, Text, TouchableOpacity, View } from 'react-native';
import { StatusBar } from 'expo-status-bar';
import { loadSession, mobileApi, persistSession } from './src/services/api';
import { AuthScreen } from './src/screens/AuthScreen';
import { CustomerFlowScreen } from './src/screens/CustomerFlowScreen';
import { MerchantFlowScreen } from './src/screens/MerchantFlowScreen';
import { themeStyles as s } from './src/styles/theme';
import type { AuthTokenResponse } from './src/types/models';

export default function App() {
  const [session, setSession] = useState<AuthTokenResponse | null>(null);

  useEffect(() => {
    loadSession().then(setSession);
  }, []);

  const handleLogout = async () => {
    if (session?.refreshToken) {
      try {
        await mobileApi.logout(session.refreshToken);
      } catch {
      }
    }
    await persistSession(null);
    setSession(null);
  };

  return (
    <SafeAreaView style={s.safe}>
      <StatusBar style="dark" />
      {!session ? (
        <AuthScreen onAuthenticated={setSession} />
      ) : (
        <>
          <View style={s.header}>
            <View>
              <Text style={s.title}>YourFood.AI</Text>
              <Text style={s.headerSubtitle}>
                {session.user.fullName} · {session.user.role === 'StoreOwner' ? 'Restaurante' : 'Cliente'}
              </Text>
            </View>
            <TouchableOpacity style={s.headerButton} onPress={handleLogout}>
              <Text style={s.buttonText}>Sair</Text>
            </TouchableOpacity>
          </View>
          {session.user.role === 'StoreOwner' ? <MerchantFlowScreen /> : <CustomerFlowScreen />}
        </>
      )}
    </SafeAreaView>
  );
}
