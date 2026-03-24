using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VirtualMemorySimulator
{
    public class VirtualMemoryArrayInt : IVirtualMemoryArray<int>
    {
        private const int PAGE_DATA_SIZE_BYTES = 512;
        private const int PAGE_HEADER_SIZE = 512;
        private const int TOTAL_PAGE_SIZE = PAGE_HEADER_SIZE + PAGE_DATA_SIZE_BYTES;
        private const int ELEMENTS_PER_PAGE = PAGE_DATA_SIZE_BYTES / sizeof(int);
        private const int BUFFER_SIZE_PAGES = 3;
        private const string SIGNATURE = "VM";
        private const char TYPE_INTEGER = 'I';

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FileHeader
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
            public byte[] Signature;
            public long ArraySize;
            public char ElementType;
            public int StringLength;
        }

        private struct PageInMemory
        {
            public long AbsolutePageNumber;
            public bool IsDirty;
            public DateTime LastAccessTime;
            public byte[] Bitmap;
            public int[] Data;
        }

        private FileStream _fileStream;
        private readonly string _filePath;
        private long _arraySize;
        private int _totalPagesInFile;
        private PageInMemory[] _pageBuffer;
        private readonly object _lockObject = new object();
        private bool _isOpen = false;

        public bool IsOpen { get { return _isOpen; } }
        public long ArraySize { get { return _arraySize; } }

        // ИСПРАВЛЕННЫЙ КОНСТРУКТОР - теперь только с двумя параметрами
        public VirtualMemoryArrayInt(string filePath, long arraySize)
        {
            _filePath = filePath;
            _arraySize = arraySize;
            _totalPagesInFile = (int)Math.Ceiling((double)arraySize / ELEMENTS_PER_PAGE);

            try
            {
                bool fileExists = File.Exists(filePath);
                _fileStream = new FileStream(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

                if (!fileExists || _fileStream.Length == 0)
                {
                    InitializeNewFile();
                }
                else
                {
                    LoadHeaderAndValidate();
                }

                _pageBuffer = new PageInMemory[BUFFER_SIZE_PAGES];
                for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
                {
                    _pageBuffer[i].Bitmap = new byte[PAGE_HEADER_SIZE];
                    _pageBuffer[i].Data = new int[ELEMENTS_PER_PAGE];
                    _pageBuffer[i].AbsolutePageNumber = -1;
                    _pageBuffer[i].IsDirty = false;
                    _pageBuffer[i].LastAccessTime = DateTime.MinValue;
                }

                for (int i = 0; i < Math.Min(BUFFER_SIZE_PAGES, _totalPagesInFile); i++)
                {
                    LoadPageIntoBuffer(i, i);
                }

                _isOpen = true;
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при инициализации виртуальной памяти: {ex.Message}", ex);
            }
        }

        private void InitializeNewFile()
        {
            Console.WriteLine($"Создание нового файла виртуальной памяти '{_filePath}'...");
            byte[] signatureBytes = Encoding.ASCII.GetBytes(SIGNATURE);
            BinaryWriter writer = new BinaryWriter(_fileStream);

            writer.Write(signatureBytes);
            writer.Write(_arraySize);
            writer.Write(TYPE_INTEGER);
            writer.Write(0); // stringLength = 0 для int

            long totalFileSize = 2 + 8 + 2 + 4 + (long)_totalPagesInFile * TOTAL_PAGE_SIZE;

            try
            {
                _fileStream.SetLength(totalFileSize);
            }
            catch (IOException ex)
            {
                throw new IOException($"Недостаточно места на диске для создания файла размером {totalFileSize} байт.", ex);
            }

            Console.WriteLine($"Файл создан. Размер: {totalFileSize} байт. Всего страниц: {_totalPagesInFile}");
            writer.Flush();
        }

        private void LoadHeaderAndValidate()
        {
            _fileStream.Seek(0, SeekOrigin.Begin);
            byte[] signatureBuffer = new byte[2];
            _fileStream.Read(signatureBuffer, 0, 2);
            string signature = Encoding.ASCII.GetString(signatureBuffer);

            if (signature != SIGNATURE)
            {
                throw new InvalidDataException($"Сигнатура файла '{signature}' не соответствует ожидаемой '{SIGNATURE}'.");
            }

            BinaryReader reader = new BinaryReader(_fileStream);
            long fileArraySize = reader.ReadInt64();
            char fileElementType = reader.ReadChar();
            int fileStringLength = reader.ReadInt32();

            if (fileArraySize != _arraySize)
            {
                throw new InvalidDataException($"Размерность массива в файле ({fileArraySize}) не соответствует указанной ({_arraySize}).");
            }

            if (fileElementType != TYPE_INTEGER)
            {
                throw new InvalidDataException($"Тип элементов в файле ({fileElementType}) не соответствует ожидаемому ({TYPE_INTEGER}).");
            }

            Console.WriteLine($"Файл '{_filePath}' открыт. Проверка заголовка пройдена.");
        }

        private long GetPageOffsetInFile(long pageNumber)
        {
            if (pageNumber < 0 || pageNumber >= _totalPagesInFile)
                throw new ArgumentOutOfRangeException(nameof(pageNumber), $"Номер страницы {pageNumber} вне диапазона (0..{_totalPagesInFile - 1})");

            const long headerSize = 2 + 8 + 2 + 4;
            return headerSize + pageNumber * TOTAL_PAGE_SIZE;
        }

        private void LoadPageIntoBuffer(int bufferSlot, long pageNumber)
        {
            if (bufferSlot < 0 || bufferSlot >= BUFFER_SIZE_PAGES)
                throw new ArgumentOutOfRangeException(nameof(bufferSlot));

            if (pageNumber < 0 || pageNumber >= _totalPagesInFile)
                throw new ArgumentOutOfRangeException(nameof(pageNumber), $"Номер страницы {pageNumber} вне допустимого диапазона (0..{_totalPagesInFile - 1}).");

            try
            {
                long offset = GetPageOffsetInFile(pageNumber);
                _fileStream.Seek(offset, SeekOrigin.Begin);

                int bytesRead = _fileStream.Read(_pageBuffer[bufferSlot].Bitmap, 0, PAGE_HEADER_SIZE);
                if (bytesRead != PAGE_HEADER_SIZE)
                    throw new IOException($"Ошибка чтения битовой карты страницы {pageNumber}. Прочитано {bytesRead} байт из {PAGE_HEADER_SIZE}.");

                byte[] dataBytes = new byte[PAGE_DATA_SIZE_BYTES];
                bytesRead = _fileStream.Read(dataBytes, 0, PAGE_DATA_SIZE_BYTES);
                if (bytesRead != PAGE_DATA_SIZE_BYTES)
                    throw new IOException($"Ошибка чтения данных страницы {pageNumber}. Прочитано {bytesRead} байт из {PAGE_DATA_SIZE_BYTES}.");

                Buffer.BlockCopy(dataBytes, 0, _pageBuffer[bufferSlot].Data, 0, PAGE_DATA_SIZE_BYTES);

                _pageBuffer[bufferSlot].AbsolutePageNumber = pageNumber;
                _pageBuffer[bufferSlot].IsDirty = false;
                _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при загрузке страницы {pageNumber}: {ex.Message}", ex);
            }
        }

        private void FlushPageFromBuffer(int bufferSlot)
        {
            if (bufferSlot < 0 || bufferSlot >= BUFFER_SIZE_PAGES)
                throw new ArgumentOutOfRangeException(nameof(bufferSlot));

            if (_pageBuffer[bufferSlot].AbsolutePageNumber == -1 || !_pageBuffer[bufferSlot].IsDirty)
                return;

            try
            {
                long pageNumber = _pageBuffer[bufferSlot].AbsolutePageNumber;
                long offset = GetPageOffsetInFile(pageNumber);
                _fileStream.Seek(offset, SeekOrigin.Begin);

                _fileStream.Write(_pageBuffer[bufferSlot].Bitmap, 0, PAGE_HEADER_SIZE);

                byte[] dataBytes = new byte[PAGE_DATA_SIZE_BYTES];
                Buffer.BlockCopy(_pageBuffer[bufferSlot].Data, 0, dataBytes, 0, PAGE_DATA_SIZE_BYTES);
                _fileStream.Write(dataBytes, 0, PAGE_DATA_SIZE_BYTES);

                _pageBuffer[bufferSlot].IsDirty = false;
                _fileStream.Flush();
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при выгрузке страницы {_pageBuffer[bufferSlot].AbsolutePageNumber}: {ex.Message}", ex);
            }
        }

        private int GetBufferSlotForElement(long elementIndex)
        {
            if (elementIndex < 0 || elementIndex >= _arraySize)
                throw new IndexOutOfRangeException($"Индекс {elementIndex} вне границ массива (0..{_arraySize - 1}).");

            if (!_isOpen)
                throw new InvalidOperationException("Массив не открыт или был закрыт.");

            long requiredPageNumber = elementIndex / ELEMENTS_PER_PAGE;

            for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
            {
                if (_pageBuffer[i].AbsolutePageNumber == requiredPageNumber)
                {
                    _pageBuffer[i].LastAccessTime = DateTime.Now;
                    return i;
                }
            }

            int slotToReplace = FindSlotForReplacement();

            FlushPageFromBuffer(slotToReplace);
            LoadPageIntoBuffer(slotToReplace, requiredPageNumber);

            return slotToReplace;
        }

        private int FindSlotForReplacement()
        {
            int oldestSlot = 0;
            DateTime oldestTime = DateTime.MaxValue;

            for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
            {
                if (_pageBuffer[i].AbsolutePageNumber == -1)
                    return i;

                if (_pageBuffer[i].LastAccessTime < oldestTime)
                {
                    oldestTime = _pageBuffer[i].LastAccessTime;
                    oldestSlot = i;
                }
            }
            return oldestSlot;
        }

        public int this[long index]
        {
            get
            {
                lock (_lockObject)
                {
                    int bufferSlot = GetBufferSlotForElement(index);
                    int offsetInPage = (int)(index % ELEMENTS_PER_PAGE);
                    return _pageBuffer[bufferSlot].Data[offsetInPage];
                }
            }
            set
            {
                lock (_lockObject)
                {
                    int bufferSlot = GetBufferSlotForElement(index);
                    int offsetInPage = (int)(index % ELEMENTS_PER_PAGE);

                    if (_pageBuffer[bufferSlot].Data[offsetInPage] != value)
                    {
                        _pageBuffer[bufferSlot].Data[offsetInPage] = value;
                        _pageBuffer[bufferSlot].IsDirty = true;

                        int byteIndex = offsetInPage / 8;
                        int bitIndex = offsetInPage % 8;
                        _pageBuffer[bufferSlot].Bitmap[byteIndex] |= (byte)(1 << bitIndex);

                        _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
                    }
                }
            }
        }

        public void Flush()
        {
            if (!_isOpen) return;

            lock (_lockObject)
            {
                try
                {
                    for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
                    {
                        FlushPageFromBuffer(i);
                    }
                    _fileStream?.Flush();
                    Console.WriteLine("Буфер синхронизирован с диском.");
                }
                catch (Exception ex)
                {
                    throw new IOException($"Ошибка при синхронизации буфера: {ex.Message}", ex);
                }
            }
        }

        public void Close()
        {
            if (_isOpen)
            {
                Flush();
                _fileStream?.Close();
                _isOpen = false;
            }
        }

        public void Dispose()
        {
            Close();
            _fileStream?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}