import { z } from 'zod';

export const UserScalarFieldEnumSchema = z.enum(['id','email','emailVerified','name','image','bio','location','phone','website','linkedIn','twitter','role','userType','isVerified','totalXP','level','tier','trustScore','verificationLevel','azoaAvatarId','azoaWalletId','azoaWalletAddress','introDismissedAt','azoaStatusCheckedAt','createdAt','updatedAt','homePlaceId','travelRadiusKm']);

export default UserScalarFieldEnumSchema;
