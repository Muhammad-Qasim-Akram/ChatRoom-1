import React, { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import { UserMinus, LogOut, Trash2, X, AlertCircle, Users } from 'lucide-react';
import { removeMember, leaveRoom, deleteRoom } from '../../api/chat';
import type { RoomDetailDto, UserSearchResultDto } from '../../types';
import './RoomMemberManagement.css';

interface RoomMemberManagementProps {
  room: RoomDetailDto | null;
  currentUserId: number;
  onRoomDeleted: () => void;
  onRoomLeft: () => void;
}

export function RoomMemberManagement({ room, currentUserId, onRoomDeleted, onRoomLeft }: RoomMemberManagementProps) {
  const [isOpen, setIsOpen] = useState(false);
  const [members, setMembers] = useState<UserSearchResultDto[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string>('');
  const [confirmAction, setConfirmAction] = useState<{ type: 'leave' | 'delete'; username?: string } | null>(null);
  const navigate = useNavigate();

  const isCreator = room?.created_by === currentUserId;

  useEffect(() => {
    if (room && room.id && room.members) {
      setMembers(room.members);
    }
  }, [room]);

  const handleRemoveMember = async (username: string) => {
    if (!room) return;
    setConfirmAction({ type: 'delete', username });
  };

  const handleLeaveRoom = () => {
    setConfirmAction({ type: 'leave' });
  };

  const handleDeleteRoom = () => {
    if (!isCreator) return;
    setConfirmAction({ type: 'delete' });
  };

  const confirmActionHandler = async () => {
    if (!room || !confirmAction) return;
    
    try {
      setError('');
      if (confirmAction.type === 'delete' && confirmAction.username) {
        // Remove specific member
        await removeMember(room.slug, confirmAction.username);
        setMembers(prev => prev.filter(m => m.username !== confirmAction.username));
      } else if (confirmAction.type === 'leave') {
        await leaveRoom(room.slug);
        setConfirmAction(null);
        setIsOpen(false);
        onRoomLeft();
        navigate('/rooms');
        return;
      } else if (confirmAction.type === 'delete' && isCreator) {
        await deleteRoom(room.slug);
        setConfirmAction(null);
        setIsOpen(false);
        onRoomDeleted();
        navigate('/rooms');
        return;
      }
    } catch (err: unknown) {
      const message = err instanceof Error ? err.message : 'Action failed';
      setError(message);
    } finally {
      setConfirmAction(null);
    }
  };

  if (!room || room.type === 'direct') {
    return null; // Direct rooms don't need member management UI in header
  }

  return (
    <div className="room-member-management">
      <button 
        type="button" 
        className="member-management-toggle"
        onClick={() => setIsOpen(!isOpen)}
        aria-expanded={isOpen}
        aria-label="Room members"
      >
        <Users size={18} />
        <span>{room.members_count}</span>
      </button>

      {isOpen && (
        <div className="member-management-dropdown">
          <div className="member-management-header">
            <h4>Members</h4>
            <button type="button" className="close-btn" onClick={() => setIsOpen(false)}>
              <X size={16} />
            </button>
          </div>

          <div className="member-list">
            {loading ? (
              <div className="member-loading">Loading members...</div>
            ) : members.length === 0 ? (
              <div className="member-empty">No members found</div>
            ) : (
              members.map((member) => (
                <div key={member.id} className="member-item">
                  <span className="member-name">{member.username}</span>
                  {member.id !== currentUserId && room.type !== 'direct' && (
                    <button
                      type="button"
                      className="member-action-btn remove"
                      onClick={() => handleRemoveMember(member.username)}
                      disabled={confirmAction !== null}
                      aria-label={`Remove ${member.username}`}
                    >
                      <UserMinus size={14} />
                    </button>
                  )}
                </div>
              ))
            )}
          </div>

          <div className="member-actions">
            <button
              type="button"
              className="action-btn leave"
              onClick={handleLeaveRoom}
              disabled={confirmAction !== null}
            >
              <LogOut size={16} /> Leave room
            </button>
            
            {isCreator && (
              <button
                type="button"
                className="action-btn delete"
                onClick={handleDeleteRoom}
                disabled={confirmAction !== null}
              >
                <Trash2 size={16} /> Delete room
              </button>
            )}
          </div>

          {error && <div className="member-error">{error}</div>}

          {confirmAction && (
            <div className="confirm-modal-overlay">
              <div className="confirm-modal">
                <p>
                  {confirmAction.type === 'leave' 
                    ? 'Are you sure you want to leave this room?' 
                    : confirmAction.username
                      ? `Remove ${confirmAction.username} from this room?`
                      : 'Are you sure you want to delete this room? This cannot be undone.'}
                </p>
                <div className="confirm-buttons">
                  <button type="button" className="btn-cancel" onClick={() => setConfirmAction(null)}>
                    Cancel
                  </button>
                  <button 
                    type="button" 
                    className={`btn-confirm ${confirmAction.type === 'delete' ? 'danger' : ''}`}
                    onClick={confirmActionHandler}
                  >
                    {confirmAction.type === 'leave' ? 'Leave' : confirmAction.username ? 'Remove' : 'Delete'}
                  </button>
                </div>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  );
}