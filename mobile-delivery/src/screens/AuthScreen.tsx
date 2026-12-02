import { useState } from 'react';
import { ScrollView, Text, TextInput, TouchableOpacity, View } from 'react-native';
import { mobileApi, persistSession } from '../services/api';
import { themeStyles as s } from '../styles/theme';
import type { AuthTokenResponse, UserRole } from '../types/models';

interface Props {
  onAuthenticated: (session: AuthTokenResponse) => void;
}

export function AuthScreen({ onAuthenticated }: Props) {
  const [mode, setMode] = useState<'login' | 'register'>('login');
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('customer@yourfood.ai');
  const [password, setPassword] = useState('Customer@123');
  const [role, setRole] = useState<UserRole>('Customer');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const handleSubmit = async () => {
    setError(null);
    setLoading(true);
    try {
      const session =
        mode === 'login'
          ? await mobileApi.login(email, password)
          : await mobileApi.register(fullName, email, password, role);
      await persistSession(session);
      onAuthenticated(session);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Erro de autenticação');
    } finally {
      setLoading(false);
    }
  };

  const handleOAuth = async (provider: string) => {
    setError(null);
    setLoading(true);
    try {
      const targetEmail =
        role === 'StoreOwner' ? `mobile.merchant.${provider}@yourfood.ai` : `mobile.customer.${provider}@yourfood.ai`;
      const session = await mobileApi.oauthExternalLogin(provider, targetEmail, `Usuário ${provider}`, role);
      await persistSession(session);
      onAuthenticated(session);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Erro OAuth2');
    } finally {
      setLoading(false);
    }
  };

  return (
    <ScrollView contentContainerStyle={s.container}>
      <View style={s.card}>
        <Text style={s.cardHeading}>YourFood.AI</Text>
        <Text style={s.subtitle}>Seu delivery favorito com avaliações inteligentes</Text>

        <View style={s.row}>
          <TouchableOpacity
            style={[s.buttonSecondary, { flex: 1 }, mode === 'login' && s.tabActive]}
            onPress={() => setMode('login')}
          >
            <Text style={mode === 'login' ? s.buttonText : s.buttonSecondaryText}>Entrar</Text>
          </TouchableOpacity>
          <TouchableOpacity
            style={[s.buttonSecondary, { flex: 1 }, mode === 'register' && s.tabActive]}
            onPress={() => setMode('register')}
          >
            <Text style={mode === 'register' ? s.buttonText : s.buttonSecondaryText}>Cadastrar</Text>
          </TouchableOpacity>
        </View>

        {error && <Text style={s.errorText}>{error}</Text>}

        {mode === 'register' && (
          <TextInput
            style={s.input}
            placeholder="Nome completo"
            placeholderTextColor="#9ca3af"
            value={fullName}
            onChangeText={setFullName}
          />
        )}

        <TextInput
          style={s.input}
          placeholder="E-mail"
          placeholderTextColor="#9ca3af"
          autoCapitalize="none"
          value={email}
          onChangeText={setEmail}
        />

        <TextInput
          style={s.input}
          placeholder="Senha"
          placeholderTextColor="#9ca3af"
          secureTextEntry
          value={password}
          onChangeText={setPassword}
        />

        <View style={s.row}>
          <TouchableOpacity
            style={[s.buttonSecondary, { flex: 1 }, role === 'Customer' && s.tabActive]}
            onPress={() => setRole('Customer')}
          >
            <Text style={role === 'Customer' ? s.buttonText : s.buttonSecondaryText}>Cliente</Text>
          </TouchableOpacity>
          <TouchableOpacity
            style={[s.buttonSecondary, { flex: 1 }, role === 'StoreOwner' && s.tabActive]}
            onPress={() => setRole('StoreOwner')}
          >
            <Text style={role === 'StoreOwner' ? s.buttonText : s.buttonSecondaryText}>Restaurante</Text>
          </TouchableOpacity>
        </View>

        <TouchableOpacity style={s.buttonPrimary} onPress={handleSubmit} disabled={loading}>
          <Text style={s.buttonText}>{loading ? 'Carregando...' : mode === 'login' ? 'Entrar' : 'Criar Conta'}</Text>
        </TouchableOpacity>

        <View style={s.row}>
          <TouchableOpacity style={[s.buttonSecondary, { flex: 1 }]} onPress={() => handleOAuth('google')}>
            <Text style={s.buttonSecondaryText}>Google OAuth2</Text>
          </TouchableOpacity>
          <TouchableOpacity style={[s.buttonSecondary, { flex: 1 }]} onPress={() => handleOAuth('github')}>
            <Text style={s.buttonSecondaryText}>GitHub OAuth2</Text>
          </TouchableOpacity>
        </View>
      </View>
    </ScrollView>
  );
}
